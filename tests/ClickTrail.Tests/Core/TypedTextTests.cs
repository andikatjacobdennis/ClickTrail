using System.Diagnostics;
using ClickTrail.Core.Input;
using ClickTrail.Core.Model;
using ClickTrail.Core.Privacy;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>A made-up program with fields, whose text can be read like that of a real one.</summary>
internal sealed class FakeForm : IShownTextReader
{
    internal sealed class Field(string? name, string? text = "")
    {
        public string Key { get; } = Guid.NewGuid().ToString("N");
        public string? Name { get; set; } = name;
        public string? Id { get; init; }
        public string? Text { get; set; } = text;
        public string ControlType { get; init; } = "edit";
        public bool IsPassword { get; init; }
        public bool IsLong { get; init; }
        public bool IsDocument { get; init; }
        public bool TakesText { get; init; } = true;
        public bool IsGone { get; set; }
        /// <summary>Called with every letter, for a field that does something with it by itself.</summary>
        public Action<Field>? Typed { get; init; }
    }

    private readonly object _gate = new();
    public List<Field> Fields { get; } = new();
    public int Focus { get; set; }
    public string? Screen { get; set; }
    public PixelRect? ScreenPlace { get; set; }
    public int Slow { get; set; }
    public int Readings, ScreenReadings;

    public FakeForm(params Field[] fields) => Fields.AddRange(fields);

    public void Do(Action<FakeForm> change) { lock (_gate) change(this); }

    private FieldReading Reading(Field f)
    {
        int i = Fields.IndexOf(f);
        return new FieldReading(f.Key, f.IsPassword ? null : f.Text)
        {
            Name = f.Name, Id = f.Id, ControlType = f.ControlType, Place = new PixelRect(10, 10 + 20 * i, 30, 12), IsPassword = f.IsPassword,
            IsLong = f.IsLong || f.IsDocument, IsDocument = f.IsDocument, TakesText = f.TakesText,
        };
    }

    public async Task<FieldReading?> ReadFieldAsync(long window)
    {
        Interlocked.Increment(ref Readings);
        if (Slow > 0) await Task.Delay(Slow);
        lock (_gate) return Focus >= 0 && Focus < Fields.Count ? Reading(Fields[Focus]) : null;
    }

    public async Task<FieldReading?> ReadAgainAsync(string key)
    {
        if (Slow > 0) await Task.Delay(Slow);
        lock (_gate) return Fields.FirstOrDefault(f => f.Key == key && !f.IsGone) is { } f ? Reading(f) : null;
    }

    public Task<ShownScreen?> ReadShownAsync(long window, bool text)
    {
        Interlocked.Increment(ref ScreenReadings);
        lock (_gate) return Task.FromResult<ShownScreen?>(new ShownScreen(text ? Screen : null, ScreenPlace));
    }

    /// <summary>Presses one key: the recorder sees it first, and a moment later the field has the letter.</summary>
    public void Press(FakeInputRun run, char letter)
    {
        int vk = letter switch { '\b' => KeyNames.VK_BACK, '\n' => KeyNames.VK_RETURN, '\t' => KeyNames.VK_TAB, ' ' => KeyNames.VK_SPACE, _ => char.ToUpperInvariant(letter) };
        run.Send(RawInputKind.KeyDown, vk: vk);
        lock (_gate)
        {
            if (Focus >= 0 && Focus < Fields.Count && Fields[Focus] is { TakesText: true } f)
            {
                if (letter == '\b') f.Text = f.Text is { Length: > 0 } t ? t[..^1] : f.Text;
                else if (letter is not ('\n' or '\t') || f.IsDocument) f.Text += letter;
                f.Typed?.Invoke(f);
            }
        }
        run.Send(RawInputKind.KeyUp, vk: vk);
    }

    public async Task TypeAsync(FakeInputRun run, string text, int gap = 30)
    {
        foreach (var letter in text)
        {
            Press(run, letter);
            await Task.Delay(gap);
        }
    }
}

public sealed class KeptTextTests
{
    [Fact]
    public void A_text_is_tidied_and_bounded_before_a_step_keeps_it()
    {
        Assert.Null(KeptText.Of(KeptTextKind.Typed, null));
        Assert.Null(KeptText.Of(KeptTextKind.Terminal, " \r\n \n"));
        Assert.Equal("Contoso", KeptText.Of(KeptTextKind.Typed, "Con\u202Etoso")!.Text);
        // The same margin before every line of a screen goes away; the rest of the columns stay.
        Assert.Equal("ORDER   4417\n  OPEN", KeptText.Of(KeptTextKind.Terminal, "    ORDER   4417\r\n      OPEN  \r\n")!.Text);
        Assert.Equal("  x", KeptText.Of(KeptTextKind.Typed, "  x")!.Text);
        var long_ = KeptText.Of(KeptTextKind.Code, string.Join('\n', Enumerable.Range(1, 900).Select(i => "line " + i)), "CSharp")!;
        Assert.Equal(KeptText.MaxLines + 1, long_.Lines().Count);
        Assert.Equal("…", long_.Lines()[^1]);
        Assert.Equal("csharp", long_.Language);
        Assert.True(KeptText.Of(KeptTextKind.Terminal, new string('x', 100_000))!.Text.Length <= KeptText.MaxLength);
    }

    [Fact]
    public void A_short_typed_text_stands_in_the_sentence_and_a_long_one_under_it()
    {
        RecordedStep Step(string? text, string? name = "Name", string? note = null, string? language = null) => new()
        {
            Action = ActionKind.TypeText, TargetName = name, TargetControlType = "edit", ApplicationName = "Order Desk", InspectionNote = note,
            Kept = KeptText.Of(KeptTextKind.Typed, text, language),
        };
        Assert.Equal("User typed “Contoso” in “Name” in Order Desk", StepText.Describe(Step("Contoso")));
        Assert.Equal("Type “Contoso” in “Name”", StepText.Heading(Step("Contoso")));
        Assert.Equal("User typed this text in “Notes” in Order Desk", StepText.Describe(Step("one\ntwo", "Notes")));
        Assert.Equal("Type this text in “Notes”", StepText.Heading(Step(new string('a', 80), "Notes")));
        Assert.Equal("Type this text in “Text”", StepText.Heading(Step("int x = 1;", "Text", language: "csharp")));
        Assert.Equal("User typed text in “Name” in Order Desk", StepText.Describe(Step(null, note: TypingNotes.UnreadNote)));
        Assert.Equal("User typed a password in “Password” in Order Desk", StepText.Describe(Step(null, "Password", TargetNamePolicy.PasswordNote)));
        Assert.Equal("Type your password in “Password”", StepText.Heading(Step(null, "Password", TargetNamePolicy.PasswordNote)));
        Assert.StartsWith("Type “Contoso”", StepText.Heading(Step("Contoso", null)));
    }

    [Theory]
    [InlineData("Password", true)] [InlineData("txtPwd", true)] [InlineData("PIN", true)] [InlineData("Your PIN:", true)] [InlineData("user_pin", true)]
    [InlineData("Security code", true)] [InlineData("CVV", true)] [InlineData("cvv2", true)] [InlineData("One-time code", true)] [InlineData("API key", true)]
    [InlineData("access_token", true)] [InlineData("Kennwort", true)] [InlineData("Mot de passe", true)] [InlineData("Contraseña", true)] [InlineData("пароль", true)]
    [InlineData("パスワード", true)] [InlineData("पासवर्ड", true)] [InlineData("password-again", true)]
    [InlineData("Shipping address", false)] [InlineData("Name", false)] [InlineData("Opinion", false)] [InlineData("Compass", false)] [InlineData("Passenger", false)]
    [InlineData("Order number", false)] [InlineData("Tangent", false)] [InlineData("", false)] [InlineData(null, false)]
    public void Names_of_secrets_are_known_in_many_languages(string? name, bool secret) => Assert.Equal(secret, SecretNames.Says(name));

    [Fact]
    public void Terminals_and_code_editors_are_known_and_others_can_be_added()
    {
        Assert.Equal(KeptTextKind.Terminal, TextPrograms.KindOf("cmd.exe"));
        Assert.Equal(KeptTextKind.Code, TextPrograms.KindOf("Notepad"));
        Assert.Null(TextPrograms.KindOf("orders.exe"));
        Assert.Null(TextPrograms.KindOf(null));
        Assert.Equal(KeptTextKind.Terminal, TextPrograms.KindOf("Orders.exe", new[] { "orders" }));
        Assert.Equal("csharp", TextPrograms.LanguageOf("● Orders.cs - My project - Example Editor"));
        Assert.Equal("yaml", TextPrograms.LanguageOf("*build.yml – Example Editor"));
        Assert.Null(TextPrograms.LanguageOf("notes.txt - Example Editor"));
        Assert.Null(TextPrograms.LanguageOf("Untitled"));
        Assert.Null(TextPrograms.LanguageOf(null));
    }
}

public sealed class TextGridTests
{
    private const string Panel = """
        ORDD01              ORDER DESK                  DATE 24.12.2026
        
        ORDER NO . . :  4417-22        STATUS :  OPEN
        CUSTOMER . . :  CONTOSO LTD    CITY . :  PUNE
        
          LINE  ITEM          QTY      PRICE
           010  PAPER A4       20     250.00
           020  PENCIL HB     100      12.50
        
        F3=EXIT   F5=REFRESH   F12=CANCEL
        """;

    /// <summary>The words of a screen as they are found on its picture: boxes that hug the letters, a little off.</summary>
    private static List<OcrLine> Read(string text, double wide, double high, int seed, double left = 7, double top = 5)
    {
        var random = new Random(seed);
        var lines = new List<OcrLine>();
        var rows = text.ReplaceLineEndings("\n").Split('\n');
        for (int row = 0; row < rows.Length; row++)
        {
            var words = new List<OcrWord>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(rows[row], @"\S+"))
            {
                double x = left + m.Index * wide + random.NextDouble() * 1.6 - 0.8, w = m.Length * wide - wide * 0.15 + random.NextDouble() * 1.6 - 0.8;
                // A dot is small and sits low; letters fill most of the row.
                bool small = m.Value is "." or ":";
                double y = top + row * high + (small ? high * 0.5 : high * 0.18) + random.NextDouble() * 1.2, h = small ? high * 0.25 : high * 0.62;
                words.Add(new OcrWord(m.Value, new PixelRect((int)Math.Round(x), (int)Math.Round(y), Math.Max(2, (int)Math.Round(w)), Math.Max(2, (int)Math.Round(h)))));
            }
            if (words.Count > 0) lines.Add(new OcrLine(words));
        }
        return lines;
    }

    [Theory]
    [InlineData(8, 16)] [InlineData(9.6, 19)] [InlineData(12, 25)] [InlineData(7.2, 15)]
    public void Words_of_a_terminal_screen_go_back_into_their_rows_and_columns(double wide, double high)
    {
        for (int seed = 1; seed <= 20; seed++)
            Assert.Equal(Panel.ReplaceLineEndings("\n"), TextGrid.Of(Read(Panel, wide, high, seed)));
    }

    [Fact]
    public void Words_out_of_order_or_too_close_never_run_into_each_other()
    {
        Assert.Equal("", TextGrid.Of(Array.Empty<OcrLine>()));
        var words = new[] { new OcrWord("two", new PixelRect(24, 0, 24, 12)), new OcrWord("one", new PixelRect(0, 0, 26, 12)), new OcrWord("below", new PixelRect(0, 40, 40, 12)) };
        Assert.Equal("one two\nbelow", TextGrid.Of(new[] { new OcrLine(words) }));
    }
}

public sealed class TypingNotesTests
{
    private static readonly WindowTarget Window = new(1, 4242, false, new PixelRect(0, 0, 800, 600));

    /// <summary>Types in a made-up form, and gives what came of it.</summary>
    private static async Task<TypedField?> TypeAsync(FakeForm form, string text, int gap = 30, int before = 200, int after = 120, Func<FieldReading, WindowTarget, bool>? isSecret = null, Action? end = null,
        Func<char, int?>? letters = null)
    {
        var notes = new TypingNotes(form, Stopwatch.GetTimestamp, Stopwatch.Frequency / 1000.0, isSecret);
        var run = new FakeInputRun();
        if (before > 0) { notes.Calm(Window); await Task.Delay(before); }
        foreach (var letter in text)
        {
            notes.Key(Stopwatch.GetTimestamp(), Window, letters is null ? letter == '\b' ? -1 : 1 : letters(letter));
            form.Press(run, letter);
            await Task.Delay(gap);
        }
        await Task.Delay(after);
        var done = notes.End(Stopwatch.GetTimestamp());
        end?.Invoke();
        Assert.NotNull(done);
        Assert.Equal(Window, done.Value.Target);
        Assert.Null(notes.End(Stopwatch.GetTimestamp()));
        return await done.Value.Field;
    }

    [Fact]
    public async Task What_stands_in_the_field_at_the_end_is_kept_with_every_correction()
    {
        var form = new FakeForm(new FakeForm.Field("Name", "") { Id = "txtName" });
        var typed = await TypeAsync(form, "Contozo\b\bso");
        Assert.Equal(new TypedField("Name", "txtName", "edit", new PixelRect(10, 10, 30, 12), "Contoso"), typed);
    }

    [Fact]
    public async Task Text_that_was_there_before_stays_in_a_short_field_and_not_in_a_long_one()
    {
        Assert.Equal("Order 44", (await TypeAsync(new FakeForm(new FakeForm.Field("Subject", "Order ")), "44"))!.Text);
        Assert.Equal("44", (await TypeAsync(new FakeForm(new FakeForm.Field("Notes", "Private words\nOrder ") { IsLong = true }), "44"))!.Text);
        // What a long field held before is not known: nothing is kept that may not have been typed.
        var unknown = await TypeAsync(new FakeForm(new FakeForm.Field("Notes", "Private words\nOrder ") { IsLong = true }), "44", before: 0);
        Assert.Null(unknown!.Text);
        Assert.Equal(TypingNotes.UnreadNote, unknown.Note);
    }

    [Fact]
    public async Task Nothing_is_kept_of_passwords_and_secrets()
    {
        var password = await TypeAsync(new FakeForm(new FakeForm.Field("Sign-in") { IsPassword = true }), "hunter2");
        Assert.Equal((null, TargetNamePolicy.PasswordNote, "Sign-in"), (password!.Text, password.Note, password.Name));
        var code = await TypeAsync(new FakeForm(new FakeForm.Field("Security code")), "123");
        Assert.Equal((null, TypingNotes.SecretNote), (code!.Text, code.Note));
        var byId = await TypeAsync(new FakeForm(new FakeForm.Field(null) { Id = "txtPin" }), "1234");
        Assert.Equal((null, TypingNotes.SecretNote), (byId!.Text, byId.Note));
        var listed = await TypeAsync(new FakeForm(new FakeForm.Field("Card number")), "4417", isSecret: (f, w) => f.Name == "Card number" && w.ProcessId == 4242);
        Assert.Equal((null, TypingNotes.SecretNote), (listed!.Text, listed.Note));
    }

    [Fact]
    public async Task Letters_that_are_commands_are_no_text()
    {
        Assert.Null(await TypeAsync(new FakeForm(new FakeForm.Field("Files") { TakesText = false, ControlType = "list" }), "jjk"));
        // The page stays as it is.
        Assert.Null(await TypeAsync(new FakeForm(new FakeForm.Field("Page", "words") { IsLong = true, Typed = f => f.Text = "words" }), "jjk"));
        Assert.Null(await TypeAsync(new FakeForm(new FakeForm.Field("Name")), "ab\b\b"));
        // Nobody says what has the keyboard: a few letters are commands, more are a text that could not be read.
        Assert.Null(await TypeAsync(new FakeForm { Focus = -1 }, "sa"));
        Assert.Equal(TypingNotes.UnreadNote, (await TypeAsync(new FakeForm { Focus = -1 }, "salt"))!.Note);
        // A page that puts much more into itself than was typed did not get that from the keyboard.
        var page = await TypeAsync(new FakeForm(new FakeForm.Field("Page", "words") { IsLong = true, Typed = f => f.Text = "words" + new string('x', 900) }), "abc");
        Assert.Equal((null, TypingNotes.UnreadNote), (page!.Text, page.Note));
    }

    [Fact]
    public async Task A_field_that_is_left_at_once_is_asked_again()
    {
        var form = new FakeForm(new FakeForm.Field("Name"), new FakeForm.Field("City", "Pune"));
        Assert.Equal("Contoso", (await TypeAsync(form, "Contoso", gap: 12, after: 0, end: () => form.Do(f => f.Focus = 1)))!.Text);

        // It is empty now, because the text was sent, and no reading had the last letters: better nothing than half of it.
        var chat = new FakeForm(new FakeForm.Field("Message"));
        var sent = await TypeAsync(chat, "Hi", gap: 1, after: 0, end: () => chat.Do(f => f.Fields[0].Text = ""));
        Assert.True(sent is null or { Text: null } or { Text: "Hi" }, sent?.Text);
        // With a short pause before it is sent, the text was read in time.
        var calm = new FakeForm(new FakeForm.Field("Message"));
        Assert.Equal("Hello", (await TypeAsync(calm, "Hello", end: () => calm.Do(f => f.Fields[0].Text = "")))!.Text);
        // The field is gone with its window.
        var gone = new FakeForm(new FakeForm.Field("Message"));
        Assert.Equal("Hello", (await TypeAsync(gone, "Hello", end: () => gone.Do(f => f.Fields[0].IsGone = true)))!.Text);
    }

    [Fact]
    public async Task Boxes_that_hand_the_keyboard_on_are_one_text()
    {
        var form = new FakeForm();
        FakeForm.Field Box(string name, int letters) => new(name) { Typed = f => { if (f.Text!.Length == letters) form.Focus++; } };
        form.Fields.AddRange(new[] { Box("Day", 2), Box("Month", 2), new FakeForm.Field("Year") });
        var typed = await TypeAsync(form, "24122026", gap: 60);
        Assert.Equal("24 12 2026", typed!.Text);
        Assert.Equal(new PixelRect(10, 10, 30, 52), typed.Place);
    }

    [Fact]
    public async Task A_text_with_a_box_that_nobody_saw_is_not_kept_without_it()
    {
        var form = new FakeForm();
        FakeForm.Field Box(string name, int letters) => new(name) { Typed = f => { if (f.Text!.Length == letters) form.Focus++; } };
        form.Fields.AddRange(new[] { Box("Day", 2), Box("Month", 2), new FakeForm.Field("Year") });
        var notes = new TypingNotes(form, Stopwatch.GetTimestamp, Stopwatch.Frequency / 1000.0);
        var run = new FakeInputRun();
        foreach (var part in new[] { "2", "412", "2026" })
        {
            // The month comes and goes in one go: no reading falls between its letters.
            form.Do(f =>
            {
                foreach (var letter in part) { notes.Key(Stopwatch.GetTimestamp(), Window); f.Press(run, letter); }
            });
            await Task.Delay(150);
        }
        var typed = await notes.End(Stopwatch.GetTimestamp())!.Value.Field;
        Assert.Equal(("Day", (string?)null, TypingNotes.UnreadNote), (typed!.Name, typed.Text, typed.Note));
        // When letters were taken back, or it is not known how many there are, what was read counts.
        form = new FakeForm();
        form.Fields.AddRange(new[] { Box("Day", 2), new FakeForm.Field("Year") });
        typed = await TypeAsync(form, "25\b4", gap: 80, letters: l => l == '\b' ? null : 1);
        Assert.Equal("25 4", typed!.Text);
    }

    [Fact]
    public async Task A_name_that_is_the_text_itself_is_left_out()
    {
        var form = new FakeForm(new FakeForm.Field("") { Typed = f => f.Name = f.Text });
        var typed = await TypeAsync(form, "Contoso");
        Assert.Equal((null, "Contoso"), (typed!.Name, typed.Text));
        Assert.Equal("City", (await TypeAsync(new FakeForm(new FakeForm.Field("City")), "City of Pune"))!.Name);
    }

    [Fact]
    public async Task Some_keys_belong_to_the_text_while_it_is_typed()
    {
        var form = new FakeForm(new FakeForm.Field("Text") { IsDocument = true, ControlType = "document" });
        var notes = new TypingNotes(form, Stopwatch.GetTimestamp, Stopwatch.Frequency / 1000.0);
        Assert.False(notes.Takes("Left", Window, false));
        notes.Key(Stopwatch.GetTimestamp(), Window);
        Assert.True(notes.IsIn(Window));
        Assert.True(notes.Takes("Left", Window, false));
        Assert.True(notes.Takes("Ctrl+Backspace", Window, true));
        Assert.False(notes.Takes("Left", Window with { Handle = 2 }, false));
        Assert.False(notes.Takes("Ctrl+S", Window, false));
        Assert.False(notes.Takes(null, Window, false));
        for (int i = 0; i < 100 && form.Readings == 0; i++) await Task.Delay(20);
        await Task.Delay(60);
        Assert.True(notes.Takes("Enter", Window, false));    // a new line of the page
        Assert.True(notes.Takes("Tab", Window, false));
        Assert.False(notes.Takes("Enter", Window, true));    // runs a command
        notes.End(Stopwatch.GetTimestamp());
        Assert.False(notes.Takes("Left", Window, false));
    }

    [Theory]
    [InlineData("", "abc", "abc")]
    [InlineData("on the table", "on the the table", "the")]
    [InlineData("a\nc", "a\nb\nc", "b")]
    [InlineData("if (a)\n    x();\n", "if (a)\n    y();\n    x();\n", "    y();")]
    [InlineData("one two three", "one 2 three", "2")]
    [InlineData("same", "same", "")]
    [InlineData("abc", "ab", "")]
    [InlineData("C:\\> ", "C:\\> dir", "dir")]
    [InlineData("aa", "aaa", "a")]
    public void Only_what_is_new_counts_as_written(string before, string after, string written) => Assert.Equal(written, TypingNotes.Written(before, after));

    [Fact]
    public void Parts_of_a_long_text_are_laid_over_each_other()
    {
        var lines = Enumerable.Range(1, 400).Select(i => $"This is line {i} of a long text.").ToList();
        string whole = string.Join('\n', lines), more = string.Join('\n', lines.Take(200).Append("A new line.").Concat(lines.Skip(200)));
        foreach (var (from, to) in new[] { (3000, 3200), (3200, 3000), (3000, 3000) })
        {
            var (before, after) = TypingNotes.Aligned(whole.Substring(from, 6000), more.Substring(to, 6100))!.Value;
            Assert.Equal("A new line.", TypingNotes.Written(before, after));
        }
        Assert.Null(TypingNotes.Aligned("short", "short too"));
        Assert.Null(TypingNotes.Aligned(new string('a', 400), new string('b', 400)));
    }
}

public sealed class TypedStepsTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeInputService _input = new();
    private readonly FakeWindows _windows = new();
    private readonly FakeCapture _capture = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly FakeForm _form = new(new FakeForm.Field("Name"), new FakeForm.Field("City"));
    private readonly FileRecordingStore _store;
    private RecordingService _service;

    public TypedStepsTests()
    {
        _store = new FileRecordingStore(_dir.Path);
        _service = Make();
        Set(typed: true);
    }

    private RecordingService Make(ITextRecognizer? ocr = null) => new(_input, _windows, new FakeInspector(), _capture, new FakeEncoder(), _store, _settings, new FakeClock(), textRecognizer: ocr, texts: _form);

    private void Set(bool typed = false, bool shown = false, string[]? apps = null, string[]? masked = null, string[]? ignored = null, string[]? hidden = null) =>
        _settings.TryUpdate(_settings.Current with
        {
            Recording = new RecordingOptions { KeepTypedText = typed, KeepShownText = shown, ShownTextApps = apps ?? Array.Empty<string>(), MaskedApps = masked ?? Array.Empty<string>(), IgnoredApps = ignored ?? Array.Empty<string>() },
            Privacy = new PrivacyOptions { HiddenControls = hidden ?? Array.Empty<string>() },
        });

    public void Dispose()
    {
        _service.ShutdownAsync().Wait(5000);
        _dir.Dispose();
    }

    private FakeInputRun Run => _input.Current;

    private async Task TypeAsync(string text) { await _form.TypeAsync(Run, text); await Task.Delay(120); }

    private static string[] Told(RecordingSession s) => s.Steps.Select(StepText.Heading).ToArray();

    [Fact]
    public async Task Typing_is_a_step_between_what_was_done_before_and_after_it()
    {
        await _service.StartAsync();
        Run.LeftClick(20, 16);
        await Task.Delay(150);
        await TypeAsync("Contoso");
        Run.Send(RawInputKind.KeyDown, vk: KeyNames.VK_TAB);
        _form.Do(f => f.Focus = 1);
        Run.Send(RawInputKind.KeyUp, vk: KeyNames.VK_TAB);
        await Task.Delay(150);
        await TypeAsync("Pune");
        var session = await _service.StopAsync();

        Assert.Equal(new[] { "Click “Save”", "Type “Contoso” in “Name”", "Press Tab", "Type “Pune” in “City”" }, Told(session));
        Assert.Equal(new[] { 1, 2, 3, 4 }, session.Steps.Select(s => s.Number));
        Assert.True(session.Steps.Zip(session.Steps.Skip(1)).All(p => p.First.Elapsed <= p.Second.Elapsed));
        var typed = session.Steps[1];
        Assert.Equal((ActionKind.TypeText, "User typed “Contoso” in “Name” in Example Editor"), (typed.Action, typed.Description));
        Assert.Equal(new KeptText(KeptTextKind.Typed, "Contoso"), typed.Kept);
        Assert.Equal(new PixelRect(10, 10, 30, 12), typed.TargetBounds);
        Assert.All(session.Steps, s => Assert.Equal(ScreenshotStatus.Captured, s.ScreenshotStatus));
        Assert.Null(typed.KeyChord);
        Assert.Equal(0, _service.FramesInFlight);
        // It is in the journal and in the saved session, too.
        Assert.Equal("Contoso", _store.Load(session.Id)!.Steps[1].Kept!.Text);
    }

    [Fact]
    public async Task Without_the_setting_nothing_is_read_and_typing_leaves_no_step()
    {
        Set();
        await _service.StartAsync();
        await TypeAsync("Contoso");
        Run.Send(RawInputKind.KeyDown, vk: KeyNames.VK_LEFT);
        Run.Send(RawInputKind.KeyUp, vk: KeyNames.VK_LEFT);
        var session = await _service.StopAsync();
        Assert.Equal(new[] { "Press Left" }, Told(session));
        Assert.Equal((0, 0), (_form.Readings, _form.ScreenReadings));
        Assert.Null(session.Steps[0].Kept);
    }

    [Theory]
    [InlineData("ignored")] [InlineData("masked")]
    public async Task Text_in_programs_that_are_left_out_is_never_read(string how)
    {
        Set(typed: true, shown: true, apps: new[] { "editor" }, masked: how == "masked" ? new[] { "editor" } : null, ignored: how == "ignored" ? new[] { "editor" } : null);
        await _service.StartAsync();
        await TypeAsync("Contoso");
        Run.Send(RawInputKind.KeyDown, vk: KeyNames.VK_F1);
        await Task.Delay(100);
        var session = await _service.StopAsync();
        Assert.Equal((0, 0), (_form.Readings, _form.ScreenReadings));
        Assert.All(session.Steps, s => Assert.Null(s.Kept));
        Assert.DoesNotContain(session.Steps, s => s.Action == ActionKind.TypeText);
    }

    [Fact]
    public async Task Moving_and_deleting_in_the_text_is_part_of_the_typing()
    {
        await _service.StartAsync();
        await TypeAsync("Contoso");
        foreach (var key in new[] { KeyNames.VK_LEFT, KeyNames.VK_HOME, KeyNames.VK_DELETE })
        {
            Run.Send(RawInputKind.KeyDown, vk: key);
            if (key == KeyNames.VK_DELETE) _form.Do(f => f.Fields[0].Text = "ontoso");
            Run.Send(RawInputKind.KeyUp, vk: key);
        }
        await Task.Delay(150);
        Run.Send(RawInputKind.KeyDown, vk: KeyNames.VK_RETURN);
        Run.Send(RawInputKind.KeyUp, vk: KeyNames.VK_RETURN);
        Run.Send(RawInputKind.KeyDown, vk: KeyNames.VK_LEFT);
        var session = await _service.StopAsync();
        Assert.Equal(new[] { "Type “ontoso” in “Name”", "Press Enter", "Press Left" }, Told(session));
    }

    [Fact]
    public async Task Another_window_a_comment_and_a_click_elsewhere_end_the_typing()
    {
        await _service.StartAsync();
        await TypeAsync("one");
        _windows.Front = _windows.Front! with { Handle = 2 };
        _form.Do(f => f.Focus = 1);
        await TypeAsync("two");
        await _service.AddCommentAsync(new CommentInput("Look here", null, FakeCapture.NewFrame(), null, Stopwatch.GetTimestamp()));
        await TypeAsync(" three");
        Run.LeftClick(10_500, 16);   // the recorder's own window
        await Task.Delay(100);
        var session = await _service.StopAsync();
        Assert.Equal(new[] { "Type “one” in “Name”", "Type “two” in “City”", "Add comment", "Type “two three” in “City”" }, Told(session));
        Assert.Equal(0, _service.FramesInFlight);
    }

    [Fact]
    public async Task A_secret_field_is_named_without_its_text_and_is_black_on_the_picture()
    {
        _form.Fields[0].Name = "Security code";
        await _service.StartAsync();
        await TypeAsync("qxzkw");
        Run.Send(RawInputKind.KeyDown, vk: KeyNames.VK_RETURN);
        var session = await _service.StopAsync();
        var step = session.Steps[0];
        Assert.Equal("User typed text in “Security code” in Example Editor", step.Description);
        Assert.Null(step.Kept);
        Assert.Equal(TypingNotes.SecretNote, step.InspectionNote);
        Assert.Equal(1, step.RedactedAreas);
        Assert.DoesNotContain("qxzkw", System.Text.Json.JsonSerializer.Serialize(session));
    }

    [Fact]
    public async Task A_terminal_shows_its_text_after_each_command_and_the_same_text_only_once()
    {
        Set(typed: true, shown: true);
        _windows.Context = new("Command window", "cmd.exe", "Command window");
        _form.Fields[0] = new FakeForm.Field("Text area", "C:\\> ") { IsLong = true, ControlType = "document" };
        _form.Screen = "C:\\> ";
        await _service.StartAsync();
        for (int i = 0; i < 250 && _form.Readings == 0; i++) await Task.Delay(20);   // it looks what stands there before anything is typed
        await Task.Delay(60);
        await TypeAsync("dir");
        _form.Do(f => f.Screen = "C:\\> dir");
        Run.Send(RawInputKind.KeyDown, vk: KeyNames.VK_RETURN);
        Run.Send(RawInputKind.KeyUp, vk: KeyNames.VK_RETURN);
        await Task.Delay(100);
        _form.Do(f => f.Screen = "C:\\> dir\n12.05  notes.txt\n\nC:\\> ");   // the answer comes a moment later
        await Task.Delay(1300);
        Run.LeftClick();
        var session = await _service.StopAsync();
        Assert.Equal(new[] { "Type “dir” in “Text area”", "Press Enter", "Click “Save”" }, Told(session));
        Assert.Equal(new KeptText(KeptTextKind.Terminal, "C:\\> dir\n12.05  notes.txt\n\nC:\\>"), session.Steps[1].Kept);
        Assert.Contains("text read from the window", session.Steps[1].InspectionNote);
        Assert.Null(session.Steps[2].Kept);
    }

    [Fact]
    public async Task A_code_editor_shows_its_text_with_its_language()
    {
        Set(shown: true);
        _windows.Context = new("Orders.cs - Example Editor", "code.exe", "Example Editor");
        _form.Screen = "    class Orders\r\n    {\r\n    }";
        await _service.StartAsync();
        Run.LeftClick();
        var session = await _service.StopAsync();
        Assert.Equal(new KeptText(KeptTextKind.Code, "class Orders\n{\n}", "csharp"), Assert.Single(session.Steps).Kept);
    }

    private sealed class Reader(params OcrWord[] words) : ITextRecognizer
    {
        public List<PixelRect> Areas { get; } = new();
        public bool IsAvailable => true;
        public Task<IReadOnlyList<OcrLine>> RecognizeAsync(string imagePath, CancellationToken cancellationToken = default) => throw new NotSupportedException("the whole picture is not needed");
        public Task<IReadOnlyList<OcrLine>> RecognizeAsync(string imagePath, PixelRect area, CancellationToken cancellationToken = default)
        {
            Areas.Add(area);
            return Task.FromResult<IReadOnlyList<OcrLine>>(new[] { new OcrLine(words) });
        }
    }

    /// <summary>Saved pictures have to be real ones here, because their size is read.</summary>
    private sealed class RealSize : ClickTrail.Core.Recording.IImageEncoder
    {
        public void EncodePng(ClickTrail.Core.Imaging.CapturedFrame frame, Stream destination)
        {
            var head = new byte[24];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(16), frame.Width);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(20), frame.Height);
            destination.Write(head);
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task A_terminal_screen_that_does_not_tell_its_text_is_read_from_the_picture(bool hidden)
    {
        // With fields to black out in that program its own text is not even asked for: the picture has them black.
        Set(shown: true, apps: new[] { "session" }, hidden: hidden ? new[] { "session: Card number" } : null);
        _windows.Context = new("Session A", "session.exe", "Session A");
        _form.Screen = hidden ? "Card number 4417" : null;
        _form.ScreenPlace = new PixelRect(4, 8, 200, 30);
        var words = new Reader(new OcrWord("ORDER", new PixelRect(0, 0, 40, 12)), new OcrWord("4417", new PixelRect(80, 0, 32, 12)), new OcrWord("OPEN", new PixelRect(0, 16, 32, 12)));
        await _service.ShutdownAsync();
        _service = new RecordingService(_input, _windows, new FakeInspector(), _capture, new RealSize(), _store, _settings, new FakeClock(), textRecognizer: words, texts: _form);
        await _service.StartAsync();
        Run.Send(RawInputKind.KeyDown, vk: KeyNames.VK_F1);
        await Task.Delay(100);
        var session = await _service.StopAsync();
        var step = Assert.Single(session.Steps);
        Assert.Equal(new KeptText(KeptTextKind.Terminal, "ORDER     4417\nOPEN"), step.Kept);
        Assert.Contains("read from the picture", step.InspectionNote);
        Assert.Equal(new PixelRect(4, 8, 60, 30), Assert.Single(words.Areas));   // only what of the window is on the picture
    }
}
