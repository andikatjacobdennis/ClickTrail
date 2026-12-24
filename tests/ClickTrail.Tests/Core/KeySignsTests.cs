using ClickTrail.Core.Input;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;
using static ClickTrail.Core.Input.KeyNames;

namespace ClickTrail.Tests.Core;

/// <summary>Shortcuts with a sign, on keyboards that have other signs in its place than a US one.</summary>
public sealed class KeySignsTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    // What each key writes without Shift. The keys that are not named have no sign there.
    private static readonly Dictionary<int, char>
        German = new() { [0xBA] = 'ü', [0xBB] = '+', [0xBC] = ',', [0xBD] = '-', [0xBE] = '.', [0xBF] = '#', [0xC0] = 'ö', [0xDB] = 'ß', [0xDC] = '^', [0xDD] = '´', [0xDE] = 'ä', [0xE2] = '<' },
        French = new() { [0xBA] = '$', [0xBB] = '=', [0xBC] = ',', [0xBE] = ';', [0xBF] = ':', [0xC0] = 'ù', [0xDB] = ')', [0xDC] = '*', [0xDD] = '^', [0xDE] = '²', [0xDF] = '!', [0xE2] = '<' },
        British = new() { [0xBA] = ';', [0xBB] = '=', [0xBC] = ',', [0xBD] = '-', [0xBE] = '.', [0xBF] = '/', [0xC0] = '\'', [0xDB] = '[', [0xDC] = '\\', [0xDD] = ']', [0xDE] = '#', [0xDF] = '`', [0xE2] = '\\' },
        Hindi = new() { ['A'] = 'ो', [0xBA] = 'च', [0xBF] = 'य', [0xC0] = 'ॊ' };

    /// <summary>A keyboard as the system tells it: a sign that waits for the next key has the highest bit.</summary>
    private static Func<int, uint> Keyboard(Dictionary<int, char> signs) => key =>
        signs.TryGetValue(key, out var sign) ? sign | (sign is '^' or '´' ? 0x80000000u : 0) : key is >= 'A' and <= 'Z' or >= '0' and <= '9' ? (uint)key : 0;

    /// <summary>A keyboard while recording; it notes what it was asked for.</summary>
    private sealed class Signs(Dictionary<int, char> signs) : IKeySigns
    {
        public List<int> Asked { get; } = new();
        public string? On(int virtualKey)
        {
            Asked.Add(virtualKey);
            return IsSign(virtualKey) && KeySigns.Printed(virtualKey, Keyboard(signs)) is { } sign && sign != Name(virtualKey) ? sign : null;
        }
    }

    [Fact]
    public void A_key_has_the_sign_that_is_printed_on_it()
    {
        Assert.Equal(new[] { "Ü", "+", "#", "Ö", "ß", "´", "Ä", "<" }, new[] { 0xBA, 0xBB, 0xBF, 0xC0, 0xDB, 0xDD, 0xDE, 0xE2 }.Select(k => KeySigns.Printed(k, Keyboard(German))));
        Assert.Equal(new[] { "$", ";", ":", "Ù", ")", "²", "!" }, new[] { 0xBA, 0xBE, 0xBF, 0xC0, 0xDB, 0xDE, 0xDF }.Select(k => KeySigns.Printed(k, Keyboard(French))));
        Assert.Equal(new[] { "'", "#", "`", ";" }, new[] { 0xC0, 0xDE, 0xDF, 0xBA }.Select(k => KeySigns.Printed(k, Keyboard(British))));
        Assert.Null(KeySigns.Printed(0xBD, Keyboard(French))); // there is no such key
        // Shortcuts are named by the Latin signs beside the letters of the language.
        Assert.All(new[] { 0xBA, 0xBF, 0xC0, 'A' }, k => Assert.Null(KeySigns.Printed(k, Keyboard(Hindi))));
        Assert.All(Enumerable.Range(1, 254).Where(k => k is >= 'A' and <= 'Z' or >= '0' and <= '9' or >= 0x60 and <= 0x87 || IsNavigationOrCommand(k)), k => Assert.False(IsSign(k)));
    }

    [Fact]
    public void The_keyboard_of_this_computer_can_be_asked()
    {
        var here = new KeySigns();
        Assert.Null(here.On('A'));
        Assert.Null(here.On(VK_RETURN));
        foreach (int key in Enumerable.Range(1, 254).Where(IsSign))
        {
            var sign = here.On(key);
            Assert.True(sign is null || sign.Length == 1 && sign != Name(key), $"0x{key:X2}: {sign}");
            Assert.NotEmpty(KeySigns.Of(key));
        }
    }

    // ------------------------------------------------------------------ while recording

    private async Task<(RecordingSession Session, Signs Keyboard)> RecordAsync(Dictionary<int, char> signs, string process, Action<Action<int[]>> press, NamingProfile? own = null)
    {
        var inputs = new FakeInputService();
        var keyboard = new Signs(signs);
        var service = new RecordingService(inputs, new FakeWindows { Context = new WindowContext("Untitled - Example Editor", process, "Example Editor") }, new FakeInspector(), new FakeCapture(), new FakeEncoder(),
            new FileRecordingStore(Path.Combine(_dir.Path, Guid.NewGuid().ToString("N"))), new InMemorySettingsService(), new FakeClock(), naming: () => new StepNaming(own is null ? Array.Empty<NamingProfile>() : new[] { own }), signs: keyboard);
        try
        {
            await service.StartAsync();
            press(keys =>
            {
                foreach (var key in keys) inputs.Current.Send(RawInputKind.KeyDown, vk: key);
                foreach (var key in keys.Reverse()) inputs.Current.Send(RawInputKind.KeyUp, vk: key);
            });
            return (await service.StopAsync(), keyboard);
        }
        finally { await service.ShutdownAsync(); }
    }

    private static (string?, string?, string?)[] Told(RecordingSession session) => session.Steps.Select(s => (s.KeyChord, s.UsKeys, s.Command)).ToArray();

    [Fact]
    public async Task A_shortcut_is_recorded_with_the_sign_on_its_key()
    {
        var (session, keyboard) = await RecordAsync(German, "code.exe", press =>
        {
            press(new[] { VK_LCONTROL, 0xBF });
            press(new[] { VK_LCONTROL, 0xBB });
            press(new[] { VK_LCONTROL, 0xBC });
            press(new[] { VK_LCONTROL, 0xE2 });
            press(new[] { 0xBA }); // typing: neither kept nor asked for
            press(new int[] { VK_LCONTROL, 'S' });
        });
        Assert.Equal(new (string?, string?, string?)[]
        {
            ("Ctrl+#", "Ctrl+/", "turn the comment on or off"), ("Ctrl++", "Ctrl+=", null), ("Ctrl+,", null, "open the settings"), ("Ctrl+<", "Ctrl+Key 0xE2", null), ("Ctrl+S", null, "save"),
        }, Told(session));
        Assert.Equal("User pressed Ctrl+# to turn the comment on or off in Example Editor", session.Steps[0].Description);
        Assert.Equal("Press Ctrl++", StepText.Heading(session.Steps[1]));
        Assert.DoesNotContain(0xBA, keyboard.Asked);
    }

    [Fact]
    public async Task What_a_shortcut_does_goes_by_its_sign_where_the_program_goes_by_it()
    {
        // The day's date is on ";" whatever its place is, and not on the "Ü" that stands where a US keyboard has it.
        var (french, _) = await RecordAsync(French, "excel.exe", press => press(new[] { VK_LCONTROL, 0xBE }));
        Assert.Equal(new (string?, string?, string?)[] { ("Ctrl+;", "Ctrl+.", "put in today's date") }, Told(french));
        var (german, _) = await RecordAsync(German, "excel.exe", press => press(new[] { VK_LCONTROL, 0xBA }));
        Assert.Equal(new (string?, string?, string?)[] { ("Ctrl+Ü", "Ctrl+;", null) }, Told(german));
        var (british, _) = await RecordAsync(British, "code.exe", press => press(new[] { VK_LCONTROL, 0xDF }));
        Assert.Equal(new (string?, string?, string?)[] { ("Ctrl+`", "Ctrl+Key 0xDF", "show or hide the terminal") }, Told(british));
    }

    [Fact]
    public async Task Own_names_are_found_by_the_sign_and_as_they_were_written_before()
    {
        var own = new NamingProfile
        {
            Name = "Orders", Programs = new[] { "orders" },
            Shortcuts = new Dictionary<string, string> { ["Ctrl+Ü"] = "look over the order", ["Ctrl+`"] = "order again", ["Ctrl+K, #"] = "count the orders" },
        };
        var (session, _) = await RecordAsync(German, "orders.exe", press =>
        {
            press(new[] { VK_LCONTROL, 0xBA });
            press(new[] { VK_LCONTROL, 0xC0 });
            press(new int[] { VK_LCONTROL, 'K' });
            press(new[] { 0xBF });
        }, own);
        Assert.Equal(new (string?, string?, string?)[]
        {
            ("Ctrl+Ü", "Ctrl+;", "look over the order"), ("Ctrl+Ö", "Ctrl+`", "order again"), ("Ctrl+K, #", "Ctrl+K, /", "count the orders"),
        }, Told(session));

        // Names given later find the same keys.
        var step = new RecordedStep { Action = ActionKind.KeyPress, KeyChord = "Ctrl+Ö", UsKeys = "Ctrl+`", ProcessName = "orders", ApplicationName = "Orders" };
        Assert.True(new StepNaming(new[] { own }).Rename(step));
        Assert.Equal("User pressed Ctrl+Ö to order again in Orders", step.Description);
    }

    [Fact]
    public void Presses_of_one_key_are_counted_as_before()
    {
        var made = new List<GroupedAction>();
        var g = new InputGrouper(new GroupingOptions { TicksPerMillisecond = 1 }, new Signs(German).On);
        long id = 0;
        void Send(RawInputKind kind, long t, int vk) => made.AddRange(g.Process(new RawInputEvent(++id, kind, t, MouseButton.None, default, 0, vk)).Emitted);
        Send(RawInputKind.KeyDown, 0, VK_LCONTROL);
        foreach (long t in new[] { 10L, 200, 400 }) { Send(RawInputKind.KeyDown, t, 0xBB); Send(RawInputKind.KeyUp, t + 30, 0xBB); }
        Send(RawInputKind.KeyDown, 600, 'C');
        made.AddRange(g.FlushAll());
        Assert.Equal(new[] { ("Ctrl+=", "Ctrl++", 3), ("Ctrl+C", null, 1) }, made.Select(m => (m.KeyChord!, m.PrintedKeys, m.RepeatCount)));
    }

    // ------------------------------------------------------------------ afterwards

    [Fact]
    public async Task A_draft_presses_the_same_key_in_a_window_and_gives_a_page_its_sign()
    {
        var store = new FileRecordingStore(_dir.Path);
        var session = new RecordingSession { StartedAt = new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero), Title = "Keys" };
        session.Steps.Add(new RecordedStep { Number = 1, Action = ActionKind.KeyPress, KeyChord = "Ctrl+Ü", UsKeys = "Ctrl+;", ProcessName = "orders", WindowTitle = "Orders", Description = "x" });
        session.Steps.Add(new RecordedStep { Number = 2, Action = ActionKind.KeyPress, KeyChord = "Ctrl+Ü", UsKeys = "Ctrl+;", PageAddress = "https://shop.example/orders", Description = "x" });
        session.Steps.Add(new RecordedStep { Number = 3, Action = ActionKind.KeyPress, KeyChord = "Ctrl+Num +", ProcessName = "orders", WindowTitle = "Orders", Description = "x" });

        // Both ways of writing them stay together in a project file, without what does not belong into one.
        string path = Path.Combine(_dir.Path, "keys.ctrail");
        session.Steps[0].UsKeys = "Ctrl+;\u202E\n";
        await new RecordingExporter(store).ExportAsync(new ExportRequest(session, path, ExportFormat.Project));
        using var doc = ProjectFile.Open(path);
        Assert.Equal(("Ctrl+Ü", "Ctrl+;"), (doc.Session.Steps[0].KeyChord, doc.Session.Steps[0].UsKeys!.Trim()));
        Assert.Null(doc.Session.Steps[2].UsKeys);

        var draft = AutomationDraftWriter.Write(doc.Session);
        Assert.Contains("Send-Keys 0x11, 0xBA      # Ctrl+Ü", draft);
        Assert.Contains("Send-PageKeys 0xE009, 0x00FC      # Ctrl+Ü", draft);
        Assert.Contains("Send-Keys 0x11, 0x6B      # Ctrl+Num +", draft);
        Assert.Null(AutomationDraftWriter.PageKeyCode("\uE012")); // a number that stands for a key is no sign
    }

    [Theory]
    [InlineData("Ctrl+#", "Control Hash")]
    [InlineData("Ctrl++", "Control Plus")]
    [InlineData("Ctrl+,", "Control Comma")]
    [InlineData("Ctrl+;, Ctrl+Ü", "Control Semicolon, then Control Ü")]
    [InlineData("Ctrl+Num +", "Control Num Plus")]
    [InlineData("Num *", "Num Star")]
    [InlineData("Alt+Shift+-", "Alt Shift Minus")]
    public void A_voice_says_the_signs_by_their_names(string keys, string said) => Assert.Equal(said, VideoText.SpokenKeys(keys));

    [Fact]
    public void The_signs_have_a_name_in_every_language()
    {
        foreach (var language in WordFile.Shipped.Prepend("en"))
        {
            var words = LanguageWords.Of(language);
            foreach (var sign in "+ - = , . / \\ ; ' ` [ ] # < : * ^ ! $ ) ´ ~ ² º ¡".Split(' '))
            {
                var said = KeyPrints.Say("Ctrl+" + sign, words);
                Assert.True(said.Split(' ', 2)[1] is { Length: > 1 } name && !name.Contains(sign, StringComparison.Ordinal), $"{language}: {sign} is said as \"{said}\"");
            }
            Assert.StartsWith(KeyPrints.Say("Num", words) + " ", KeyPrints.Say("Num +", words));
        }
    }

    [Fact]
    public void The_plus_beside_the_numbers_has_its_own_key_in_a_video()
    {
        Assert.Equal(new[] { new[] { "Ctrl", "Num Plus" } }, KeyStrokes.Groups("Ctrl+Num +"));
        Assert.Equal("Num +", KeyStrokes.Cap("Num Plus", KeyboardKind.Pc));
        Assert.Null(KeyStrokes.Problem("Ctrl+Num +"));
        Assert.Equal("Ü", KeyStrokes.Cap("ü", KeyboardKind.Pc));
    }
}
