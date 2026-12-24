using ClickTrail.Core.Model;
using ClickTrail.Core.Text;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Keyboard shortcuts on the screen: each key pressed in turn, named for the keyboard, sequences, stacking.</summary>
public sealed class KeysTests
{
    private static T Sta<T>(Func<T> work)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { result = work(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw error;
        return result;
    }

    private static VideoComposition Video(params Overlay[] keys) => new()
    {
        Title = "Keys",
        Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false, Captions = false },
        Scenes =
        {
            new Scene { Kind = SceneKind.Card, Title = "Shortcuts", Seconds = 6, Narration = "First save the file. Then comment the line out.", Overlays = keys.ToList() },
        },
    };

    [Fact]
    public void A_shortcut_is_read_as_groups_of_keys_named_for_the_keyboard()
    {
        Assert.Equal(new[] { new[] { "Ctrl", "Shift", "S" } }, KeyStrokes.Groups("Ctrl+Shift+S").Select(g => g.ToArray()));
        Assert.Equal(new[] { new[] { "Ctrl", "K" }, new[] { "Ctrl", "C" } }, KeyStrokes.Groups("Ctrl+K, Ctrl+C").Select(g => g.ToArray()));
        Assert.Equal(KeyStrokes.Groups("Ctrl+K, Ctrl+C").Select(g => g.ToArray()), KeyStrokes.Groups("Ctrl+K then Ctrl+C").Select(g => g.ToArray()));
        Assert.Equal(new[] { "Ctrl", "Plus" }, KeyStrokes.Groups("Ctrl++").Single());
        Assert.Equal(new[] { "Ctrl", "Comma" }, KeyStrokes.Groups("Ctrl+,").Single());
        // "Mod" is Ctrl on a PC keyboard and the command key on the other; modifiers take each keyboard's names.
        Assert.Equal("Ctrl", KeyStrokes.Cap("Mod", KeyboardKind.Pc));
        Assert.Equal("⌘", KeyStrokes.Cap("Mod", KeyboardKind.Command));
        Assert.Equal("Alt", KeyStrokes.Cap("alt", KeyboardKind.Pc));
        Assert.Equal("⌥ Option", KeyStrokes.Cap("Alt", KeyboardKind.Command));
        Assert.Equal("⇧ Shift", KeyStrokes.Cap("Shift", KeyboardKind.Pc));
        Assert.Equal("↑", KeyStrokes.Cap("Up", KeyboardKind.Pc));
        Assert.Equal("Enter ↵", KeyStrokes.Cap("Enter", KeyboardKind.Pc));
        Assert.Equal("S", KeyStrokes.Cap("s", KeyboardKind.Pc));
        Assert.Equal("F5", KeyStrokes.Cap("F5", KeyboardKind.Pc));
        // Named as on a keyboard elsewhere: the sign beside the name that was written.
        Assert.Equal(("⇧ Umschalt", "Entrée ↵", "←", "Entf"), (KeyStrokes.Cap("Umschalt", KeyboardKind.Pc), KeyStrokes.Cap("Entrée", KeyboardKind.Pc),
            KeyStrokes.Cap("Links", KeyboardKind.Pc), KeyStrokes.Cap("Entf", KeyboardKind.Pc)));
    }

    [Fact]
    public void Each_key_goes_down_in_turn_and_a_group_comes_up_together()
    {
        var plan = KeyStrokes.Plan("Ctrl+K, Ctrl+C", 1.0);
        Assert.Equal(4, plan.Count);
        Assert.Equal(1.0 + KeyStrokes.Lead, plan[0].Down, 9);
        Assert.Equal(plan[0].Down + KeyStrokes.Between, plan[1].Down, 9);
        Assert.Equal(plan[0].Up, plan[1].Up);
        Assert.Equal(plan[1].Down + KeyStrokes.Hold, plan[1].Up, 9);
        // The second group follows once the first is up.
        Assert.Equal(1, plan[2].Group);
        Assert.Equal(plan[1].Up + KeyStrokes.NextGroup, plan[2].Down, 9);
        Assert.Equal(plan[3].Up, KeyStrokes.Done("Ctrl+K, Ctrl+C", 1.0));
    }

    [Fact]
    public void Shortcuts_are_checked_before_rendering()
    {
        var c = Video(
            new Overlay { Type = OverlayType.Keys },
            new Overlay { Type = OverlayType.Keys, Text = "Ctrl+S,,Ctrl+C" },
            new Overlay { Type = OverlayType.Keys, Text = "Ctrl+Alt+Shift+Win+Fn+S" },
            new Overlay { Type = OverlayType.Keys, Text = "Ctrl+S", Command = new string('x', 41), Theme = "blue", Size = 3 },
            new Overlay { Type = OverlayType.Keys, Text = "Ctrl+S", At = new Moment { Word = " " } });
        var problems = c.Validate().ToList();
        Assert.Contains("Scene 1: a keys overlay needs \"text\": the keys, such as \"Ctrl+S\" or \"Ctrl+K, Ctrl+C\".", problems);
        Assert.Contains("Scene 1: a keys overlay has an empty group of keys in \"Ctrl+S,,Ctrl+C\".", problems);
        Assert.Null(KeyStrokes.Problem("Ctrl+, , Ctrl+C"));   // the comma key, then Ctrl+C
        Assert.Contains("Scene 1: a keys overlay holds up to 5 keys in a group.", problems);
        Assert.Contains("Scene 1: a keys overlay's \"command\" must be up to 40 characters.", problems);
        Assert.Contains("Scene 1: a keys overlay's \"theme\" must be \"light\" or \"dark\".", problems);
        Assert.Contains("Scene 1: a keys overlay's \"size\" must be 0.5 to 2 (1 is the usual size).", problems);
        Assert.Contains("Scene 1: an overlay's \"at\": its \"word\" is empty.", problems);
        Assert.Empty(Video(new Overlay { Type = OverlayType.Keys, Text = "Ctrl+K then Ctrl+C", Command = "Comment", Theme = "dark", Size = 1.5 }).Validate());
    }

    [Fact]
    public void A_shortcut_comes_at_its_word_with_a_key_sound_for_each_key_and_then_goes()
    {
        var c = Video(new Overlay { Type = OverlayType.Keys, Text = "Ctrl+S", Command = "Save", At = new Moment { Word = "save" } });
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 4.0 });
        var o = c.Scenes[0].Overlays[0];
        Assert.Equal(LessonSchedule.WordTime(t.NarrationWords(0), "save"), o.Start);
        // A key sound as each key goes down, and no pop as well.
        Assert.Equal(KeyStrokes.Plan("Ctrl+S", o.Start).Select(k => k.Down), t.ShortcutTimes(0));
        Assert.DoesNotContain(CompositionSound.EffectTimes(t, 0), e => e.Effect == CompositionSound.SoundEffect.Pop);
        // It stays a while after its keys come up, then goes; with its own end it stays until then.
        double done = KeyStrokes.Done("Ctrl+S", o.Start);
        Assert.Equal(Math.Min(t.Lengths[0], done + KeyStrokes.KeepSeconds), t.OverlayEnd(0, o), 9);
        o.End = 5.5;
        Assert.Equal(5.5, t.OverlayEnd(0, o));
    }

    [Fact]
    public void Keys_go_down_as_they_are_pressed_and_shortcuts_stack_up() => Sta(() =>
    {
        static int Count(byte[] px, byte r, byte g, byte b)
        {
            int n = 0;
            for (int i = 0; i < px.Length; i += 4) if (px[i + 2] == r && px[i + 1] == g && px[i] == b) n++;
            return n;
        }
        var c = Video(new Overlay { Type = OverlayType.Keys, Text = "Ctrl+S", Start = 1, End = 5, Color = "#22C55E" });
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 4.0 });
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        var plan = KeyStrokes.Plan("Ctrl+S", 1);
        var before = r.Render(plan[0].Down - 0.02);   // shown in full (it fades in over 0.2 s), not yet pressed
        var pressed = r.Render(plan[1].Down + 0.08);
        var after = r.Render(plan[1].Up + 0.3);
        // Up, a cap's face is near white; pressed, it is darker.
        Assert.True(Count(before, 0xF8, 0xFA, 0xFC) > 400, $"{Count(before, 0xF8, 0xFA, 0xFC)}");
        Assert.True(Count(pressed, 0xE2, 0xE8, 0xF0) > 400 && Count(pressed, 0xF8, 0xFA, 0xFC) < 100, $"{Count(pressed, 0xE2, 0xE8, 0xF0)}");
        Assert.True(Count(after, 0xF8, 0xFA, 0xFC) > 400);
        // The bar in the overlay's colour beside it.
        int bar = Count(after, 0x22, 0xC5, 0x5E);
        Assert.True(bar > 50, $"{bar}");

        // Two shortcuts on screen at once stack up rather than cover each other.
        c.Scenes[0].Overlays.Add(new Overlay { Type = OverlayType.Keys, Text = "Ctrl+K, Ctrl+C", Start = 2, End = 5, Color = "#22C55E" });
        var both = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 4.0 });
        using var r2 = new CompositionRenderer(both, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        int bars = Count(r2.Render(4.5), 0x22, 0xC5, 0x5E);
        Assert.True(bars > bar * 1.7, $"{bar} → {bars}");
        Assert.Empty(ContentChecks.Shortcuts(both));
        return 0;
    });

    [Fact]
    public void The_program_gives_the_words_under_well_known_keys() => Sta(() =>
    {
        // The same picture as with the words written out.
        static byte[] Frame(Overlay keys)
        {
            var c = Video(keys);
            using var r = new CompositionRenderer(new CompositionTimeline(c, new Dictionary<int, double> { [0] = 4.0 }), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
            return r.Render(2.5);
        }
        var named = Frame(new Overlay { Type = OverlayType.Keys, Text = "Ctrl+K, Ctrl+C", Program = "code-editor", Start = 1, End = 5 });
        Assert.Equal(Frame(new Overlay { Type = OverlayType.Keys, Text = "Ctrl+K, Ctrl+C", Command = ShortcutNames.Caption(ShortcutNames.Of("code-editor", "Ctrl+K, Ctrl+C")!), Start = 1, End = 5 }), named);
        Assert.NotEqual(Frame(new Overlay { Type = OverlayType.Keys, Text = "Ctrl+K, Ctrl+C", Start = 1, End = 5 }), named);
        // The author's own words come first.
        Assert.Equal(Frame(new Overlay { Type = OverlayType.Keys, Text = "Ctrl+S", Command = "Keep it", Start = 1, End = 5 }), Frame(new Overlay { Type = OverlayType.Keys, Text = "Ctrl+S", Command = "Keep it", Program = "any", Start = 1, End = 5 }));

        IReadOnlyList<ContentNote> Notes(string keys, string program) =>
            ContentChecks.Shortcuts(new CompositionTimeline(Video(new Overlay { Type = OverlayType.Keys, Text = keys, Program = program, Start = 1 }), new Dictionary<int, double> { [0] = 4.0 }));
        Assert.Empty(Notes("Ctrl+S", "any"));
        Assert.Contains("write its \"command\"", Assert.Single(Notes("Ctrl+Alt+F7", "code-editor")).Text);
        var unknown = Assert.Single(Notes("Ctrl+Alt+F7", "orders")).Text;
        Assert.Contains("code-editor", unknown); // the kinds that can be named
        Assert.Contains(Video(new Overlay { Type = OverlayType.Keys, Text = "Ctrl+S", Program = new string('x', 61) }).Validate(), p => p.Contains("\"program\" must be up to 60 characters", StringComparison.Ordinal));
        return 0;
    });

    [Fact]
    public void Shortcuts_too_close_together_are_named()
    {
        var c = Video(
            new Overlay { Type = OverlayType.Keys, Text = "Ctrl+K, Ctrl+C", Start = 1 },
            new Overlay { Type = OverlayType.Keys, Text = "Ctrl+S", Start = 1.3 },
            new Overlay { Type = OverlayType.Keys, Text = "F5", Start = 2.5, End = 5 },
            new Overlay { Type = OverlayType.Keys, Text = "F6", Start = 3.5, End = 5 },
            new Overlay { Type = OverlayType.Keys, Text = "F7", Start = 4, End = 5 });
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 4.0 });
        var notes = ContentChecks.Shortcuts(t);
        Assert.Contains(notes, n => n.Text.StartsWith("\"Ctrl+S\" starts before the keys of \"Ctrl+K, Ctrl+C\" are all pressed", StringComparison.Ordinal));
        // When F6 comes, Ctrl+K…, Ctrl+S (each kept 2.5 s after its keys) and F5 are still on screen.
        Assert.Contains(notes, n => n.Text.StartsWith("4 shortcuts show at once when \"F6\" comes: only the newest 3 are shown", StringComparison.Ordinal));
    }
}
