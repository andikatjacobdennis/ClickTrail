using System.IO;
using ClickTrail.Core.Input;
using ClickTrail.Core.Model;
using ClickTrail.Core.Privacy;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using ClickTrail.Core.Video;
using Xunit;
using static ClickTrail.Core.Input.KeyNames;

namespace ClickTrail.Tests.Core;

/// <summary>What shortcuts do, the names people give to controls, and cells named by their place.</summary>
public sealed class StepNamingTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    // ------------------------------------------------------------------ the shortcuts that are known

    [Fact]
    public void Every_known_shortcut_can_be_pressed_and_says_what_it_does()
    {
        // Each key has the name that a recording gives it.
        var keys = Enumerable.Range(1, 254).Select(Name).Append("Ctrl").Append("Alt").Append("Shift").Append("Win").ToHashSet(StringComparer.Ordinal);
        foreach (var kind in Enum.GetValues<ProgramKind>())
        {
            var seen = new HashSet<string>();
            foreach (var (written, does) in ShortcutNames.Written(kind))
            {
                Assert.Null(KeyStrokes.Problem(written));
                foreach (var key in KeyStrokes.Groups(written).SelectMany(g => g)) Assert.True(keys.Contains(key == "Comma" ? "," : key == "Plus" ? "=" : key), $"{kind}: {written} has a key that is recorded with another name: {key}");
                Assert.True(char.IsLower(does[0]) && !does.EndsWith('.') && does.Length <= 60, $"{kind}: {written} = {does}");
                seen.Add(written);
            }
            Assert.NotEmpty(ShortcutNames.For(kind));
        }
        // Within one set nothing stands twice; a set may say something else than the usual one.
        foreach (var kind in Enum.GetValues<ProgramKind>())
        {
            var written = ShortcutNames.Written(kind).Select(w => ShortcutNames.Same(w.Keys)).ToList();
            int usual = ShortcutNames.Written(ProgramKind.Other).Count();
            var own = written.Take(Math.Max(0, written.Count - usual)).ToList();
            Assert.Equal(own.Count, own.Distinct().Count());
        }
    }

    [Theory]
    [InlineData("shift + Alt+a", "ALT+SHIFT+A")]
    [InlineData("Ctrl+K then Ctrl+C", "CTRL+K, CTRL+C")]
    [InlineData("Control+Plus", "CTRL+=")]
    [InlineData("Ctrl+,", "CTRL+,")]
    [InlineData("Ctrl+-", "CTRL+-")]
    [InlineData("Win+Shift+s", "WIN+SHIFT+S")]
    [InlineData("Ctrl+PgDn", "CTRL+PAGE DOWN")]
    public void The_same_keys_are_written_one_way(string written, string same) => Assert.Equal(same, ShortcutNames.Same(written));

    [Theory]
    [InlineData("Strg+Umschalt+Entf", "CTRL+SHIFT+DELETE")]
    [InlineData("Ctrl+Maj+Échap", "CTRL+SHIFT+ESC")]
    [InlineData("Ctrl+Mayús+Re Pág", "CTRL+SHIFT+PAGE UP")]
    [InlineData("Alt+Bild ab", "ALT+PAGE DOWN")]
    [InlineData("Ctrl+Espaço", "CTRL+SPACE")]
    [InlineData("Strg+K, Strg+Pos1", "CTRL+K, CTRL+HOME")]
    public void Keys_can_be_written_as_they_are_called_on_keyboards_elsewhere(string written, string same)
    {
        Assert.Equal(same, ShortcutNames.Same(written));
        Assert.True(ShortcutNames.CanBePressed(written));
    }

    [Fact]
    public void The_names_that_each_language_gives_the_keys_lead_back_to_them()
    {
        const string English = "Ctrl, Alt, Shift, Win, Enter, Esc, Tab, Space, Backspace, Delete, Insert, Home, End, Page Up, Page Down, Left, Right, Up, Down, Menu, Num";
        var keys = English.Split(", ");
        foreach (var language in ClickTrail.Core.Text.WordFile.Shipped)
        {
            var printed = ClickTrail.Core.Text.WordFile.Of(language)!.Words[English].For(language, null)!.Split(", ");
            Assert.Equal(keys.Length, printed.Length);
            for (int i = 0; i < keys.Length; i++) Assert.Equal((language, ShortcutNames.Same("Alt+" + keys[i])), (language, ShortcutNames.Same("Alt+" + printed[i])));
        }
    }

    [Fact]
    public void What_keys_do_depends_on_the_program()
    {
        Assert.Equal("save", StepNaming.Known.CommandOf("example.exe", "Ctrl+S"));
        Assert.Null(StepNaming.Known.CommandOf("example", "Ctrl+Y")); // not the same in every program
        Assert.Null(StepNaming.Known.CommandOf("example", "Ctrl+F7"));
        Assert.Null(StepNaming.Known.CommandOf("example", null));
        Assert.Equal("comment the selection", ShortcutNames.For(ProgramKind.CodeEditor)["CTRL+K, CTRL+C"]);
        Assert.Equal("open the last closed tab again", ShortcutNames.For(ProgramKind.Browser)["CTRL+SHIFT+T"]);
        Assert.False(ShortcutNames.For(ProgramKind.Terminal).ContainsKey("CTRL+C")); // there it stops a program
        Assert.Equal("copy", ShortcutNames.For(ProgramKind.Terminal)["CTRL+SHIFT+C"]);
        // Kinds can be named where no program runs.
        Assert.Equal(ProgramKind.CodeEditor, ShortcutNames.KindOf("code-editor"));
        Assert.Null(ShortcutNames.Known("example"));
        Assert.Equal("Comment the selection", ShortcutNames.Caption("comment the selection"));
        Assert.Equal(40, ShortcutNames.Caption(new string('x', 60))!.Length);
        Assert.Null(ShortcutNames.Caption(" "));
    }

    // ------------------------------------------------------------------ keys pressed one after the other

    private sealed class Sequences : IKeySequences
    {
        public bool Begin(string keys) => ShortcutNames.Same(keys) == "CTRL+K";
        public bool Are(string keys) => ShortcutNames.Same(keys) is "CTRL+K, CTRL+C" or "CTRL+K, S" or "CTRL+K, CTRL+K";
    }

    private readonly List<GroupedAction> _emitted = new();
    private long _id;

    private InputDisposition Down(InputGrouper g, long t, int vk, IKeySequences? sequences)
    {
        var r = g.Process(new RawInputEvent(++_id, RawInputKind.KeyDown, t, MouseButton.None, default, 0, vk), false, sequences);
        _emitted.AddRange(r.Emitted);
        return r.Disposition;
    }

    private void Up(InputGrouper g, long t, int vk) => _emitted.AddRange(g.Process(new RawInputEvent(++_id, RawInputKind.KeyUp, t, MouseButton.None, default, 0, vk)).Emitted);

    [Fact]
    public void Keys_pressed_one_after_the_other_are_one_shortcut_when_the_program_has_it()
    {
        var g = new InputGrouper(new GroupingOptions { TicksPerMillisecond = 1 });
        var known = new Sequences();
        Down(g, 0, VK_LCONTROL, known);
        Assert.Equal(InputDisposition.StartsAction, Down(g, 10, 'K', known));
        Up(g, 60, 'K');
        Assert.Equal(3010, g.NextDeadline); // the next key is waited for
        Assert.Equal(InputDisposition.ContinuesAction, Down(g, 1800, 'C', known));
        Assert.Equal(2800, g.NextDeadline); // nothing can follow any more
        Assert.Equal(InputDisposition.Ignore, Down(g, 2100, 'C', known)); // the key is still held
        Up(g, 2200, 'C');
        Up(g, 2210, VK_LCONTROL);
        _emitted.AddRange(g.FlushAll());
        var one = Assert.Single(_emitted);
        Assert.Equal("Ctrl+K, Ctrl+C", one.KeyChord);
        Assert.Equal(1, one.RepeatCount);
        Assert.Equal(2, one.OriginEventId); // the picture from before anything happened
    }

    [Fact]
    public void A_letter_ends_a_shortcut_only_when_the_shortcut_is_known()
    {
        var g = new InputGrouper(new GroupingOptions { TicksPerMillisecond = 1 });
        var known = new Sequences();
        void Prefix(long t) { Down(g, t, VK_LCONTROL, known); Down(g, t + 1, 'K', known); Up(g, t + 20, 'K'); Up(g, t + 21, VK_LCONTROL); }

        Prefix(0);
        Assert.Equal(InputDisposition.ContinuesAction, Down(g, 300, 'S', known));
        Up(g, 320, 'S');
        Prefix(5000);
        Assert.Equal(InputDisposition.Ignore, Down(g, 5300, 'Q', known)); // typing: never kept
        Up(g, 5320, 'Q');
        Prefix(10_000);
        Down(g, 14_000, 'S', known); // too late: typing
        Up(g, 14_020, 'S');
        _emitted.AddRange(g.FlushAll());
        Assert.Equal(new[] { "Ctrl+K, S", "Ctrl+K", "Ctrl+K" }, _emitted.Select(e => e.KeyChord));
        Assert.DoesNotContain(_emitted, e => e.KeyChord!.Contains('Q'));
    }

    [Fact]
    public void Without_a_known_shortcut_nothing_changes()
    {
        foreach (var known in new IKeySequences?[] { null, StepNaming.Known.SequencesIn("example") })
        {
            _emitted.Clear();
            var g = new InputGrouper(new GroupingOptions { TicksPerMillisecond = 1 });
            Down(g, 0, VK_LCONTROL, known);
            foreach (var (t, key) in new[] { (10L, 'K'), (200L, 'C'), (400L, 'C') }) { Down(g, t, key, known); Up(g, t + 30, key); }
            _emitted.AddRange(g.FlushAll());
            Assert.Equal(new[] { ("Ctrl+K", 1), ("Ctrl+C", 2) }, _emitted.Select(e => (e.KeyChord!, e.RepeatCount)));
        }
    }

    // ------------------------------------------------------------------ names of one's own

    private static NamingProfile Orders => new()
    {
        Name = "Orders", Programs = new[] { "editor" },
        Shortcuts = new Dictionary<string, string> { ["F6"] = "Book the order", ["Ctrl+S"] = "send the order", ["Ctrl+B, 1"] = "open the first book" },
        Controls = new Dictionary<string, string> { ["Text1"] = "Customer number", ["cmdOK"] = "OK", ["Save"] = "Save the order" },
        NoteIds = true, Tables = new TableNaming(),
    };

    [Fact]
    public void Own_names_come_before_the_known_ones_and_only_in_their_program()
    {
        var naming = new StepNaming(new[] { Orders });
        Assert.Equal("Book the order", naming.CommandOf("EDITOR.EXE", "f6"));
        Assert.Equal("send the order", naming.CommandOf("editor", "Ctrl+S"));
        Assert.Equal("save", naming.CommandOf("other", "Ctrl+S"));
        Assert.True(naming.SequencesIn("editor").Begin("Ctrl+B"));
        Assert.True(naming.SequencesIn("editor").Are("Ctrl+B, 1"));
        Assert.False(naming.SequencesIn("other").Begin("Ctrl+B"));
        Assert.Equal("Customer number", naming.ControlOf("editor", null, "text1"));
        Assert.Equal("OK", naming.ControlOf("editor", "CMDOK", null));
        Assert.Null(naming.ControlOf("editor", "Cancel", "7"));
        Assert.Null(naming.ControlOf("other", "Save", null));
        Assert.NotNull(naming.TablesIn("editor"));
        Assert.Null(naming.TablesIn("other"));
        Assert.True(naming.NotesIds("editor"));
        Assert.Null(naming.ControlOf(null, "Save", null)); // nothing is known about the program
    }

    [Fact]
    public void A_recorded_step_can_be_given_its_names_later()
    {
        var naming = new StepNaming(new[] { Orders });
        var keys = new RecordedStep { Action = ActionKind.KeyPress, KeyChord = "F6", ProcessName = "editor", ApplicationName = "Example Editor" };
        Assert.True(naming.Rename(keys));
        Assert.Equal("User pressed F6 to book the order in Example Editor", keys.Description);
        Assert.Equal("Press F6 to book the order", StepText.Heading(keys));
        Assert.False(naming.Rename(keys)); // nothing left to do

        var menu = new RecordedStep { Action = ActionKind.LeftClick, TargetName = "Save", TargetPath = "File › Save", ProcessName = "editor", DropTargetName = "cmdOK" };
        Assert.True(naming.Rename(menu));
        Assert.Equal(("Save the order", "File › Save the order", "OK"), (menu.TargetName, menu.TargetPath, menu.DropTargetName));

        var written = new RecordedStep { Action = ActionKind.KeyPress, KeyChord = "Ctrl+S", ProcessName = "other", Description = "Keep your work.", DescriptionEdited = true };
        Assert.True(naming.Rename(written));
        Assert.Equal("Keep your work.", written.Description);
        Assert.Equal("save", written.Command);
    }

    [Fact]
    public void What_keys_do_stands_behind_them_in_every_text()
    {
        var step = new RecordedStep { Action = ActionKind.KeyPress, KeyChord = "Ctrl+K, Ctrl+C", Command = "comment the selection", RepeatCount = 2, ApplicationName = "Example Editor" };
        Assert.Equal("User pressed Ctrl+K, Ctrl+C 2 times to comment the selection in Example Editor", StepText.Describe(step));
        Assert.Equal("Press Control K, then Control C to comment the selection", VideoText.Narration(step));
        Assert.Contains(StepDetails.For(step, step.Timestamp), d => d is ("Command", "comment the selection"));
        step.Command = "PDF export";
        Assert.EndsWith("to PDF export", StepText.Heading(step));
        step.Command = null;
        Assert.Equal("Press Ctrl+K, Ctrl+C", StepText.Heading(step));
        Assert.Equal("Control Minus", VideoText.SpokenKeys("Ctrl+-"));
        Assert.Equal("Control Shift S", VideoText.SpokenKeys("Ctrl+Shift+S"));
    }

    // ------------------------------------------------------------------ files and lines

    [Fact]
    public void Names_are_kept_in_files_and_come_back_the_same()
    {
        var folder = new NamingProfiles(Path.Combine(_dir.Path, "Names"));
        Assert.Empty(folder.All(out _));
        var measured = Orders with { Name = "A/B: desk", Tables = new TableNaming { Headings = 20, Rows = 18, Columns = new[] { new TableColumn("Customer", 120), new TableColumn("Amount due", 80) }, Controls = new[] { "Sheet" } } };
        folder.Replace(new[] { Orders, measured, Orders with { Programs = new[] { "second" } } });
        File.WriteAllText(Path.Combine(folder.Folder, "broken.names.json"), "{ \"schema\": \"clicktrail.names.v1\" ");
        var back = folder.All(out int unread);
        Assert.Equal(1, unread);
        Assert.Equal(new[] { "A/B: desk", "Orders", "Orders" }, back.Select(p => p.Name));
        Assert.Equal(measured.ToJson(), back[0].ToJson());
        Assert.Equal(Orders.ToJson(), back.Single(p => p.IsFor("editor") && p.Name == "Orders").ToJson());

        folder.Replace(back.Take(1).ToList());
        Assert.Equal(new[] { "A_B_ desk.names.json", "broken.names.json" }, Directory.GetFiles(folder.Folder).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal)); // what could not be read stays
    }

    [Theory]
    [InlineData("""{ "schema": "clicktrail.names.v1", "names": { "name": "X", "programs": ["x"], "shortcuts": { "Ctrl+": "save" } } }""", "is not a shortcut")]
    [InlineData("""{ "schema": "clicktrail.names.v1", "names": { "name": "X", "programs": ["x"], "shortcuts": { "Ctrl+S": "save", "ctrl + s": "send" } } }""", "is there twice")]
    [InlineData("""{ "schema": "clicktrail.names.v1", "names": { "name": "X", "programs": [] } }""", "which program")]
    [InlineData("""{ "schema": "clicktrail.names.v1", "names": { "programs": ["x"] } }""", "title")]
    [InlineData("""{ "schema": "clicktrail.names.v1", "names": { "name": "X", "programs": ["x"], "tables": { "rows": -1 } } }""", "between 0 and 500")]
    [InlineData("""{ "schema": "clicktrail.names.v1", "names": { "name": "X", "programs": ["x"], "tables": { "columns": [ { "name": "A", "width": 0 } ] } } }""", "its width")]
    [InlineData("""{ "schema": "clicktrail.look.v1", "look": { } }""", "clicktrail.names.v1")]
    [InlineData("nothing", "holds no names")]
    public void A_file_that_cannot_be_used_says_why(string json, string says) => Assert.Contains(says, Assert.Throws<InvalidDataException>(() => NamingProfile.FromJson(json)).Message);

    [Fact]
    public void Lines_are_read_as_people_type_them()
    {
        var names = NamingProfile.FromLines("Ctrl+S = save\r\n\r\n  F6=book the order \nCtrl+= = make it larger", out var problem);
        Assert.Null(problem);
        Assert.Equal(new[] { ("Ctrl+S", "save"), ("F6", "book the order"), ("Ctrl+=", "make it larger") }, names.Select(n => (n.Key, n.Value)));
        Assert.Equal(names, NamingProfile.FromLines(NamingProfile.Lines(names), out _));
        NamingProfile.FromLines("Ctrl+S save", out problem);
        Assert.Contains("equals sign", problem);
        NamingProfile.FromLines("F6 = a\nF6 = b", out problem);
        Assert.Contains("twice", problem);

        var columns = NamingProfile.ColumnsFrom("Customer 120, Amount due 80", out problem);
        Assert.Null(problem);
        Assert.Equal(new[] { new TableColumn("Customer", 120), new TableColumn("Amount due", 80) }, columns);
        Assert.Equal("Customer 120, Amount due 80", NamingProfile.Line(columns));
        NamingProfile.ColumnsFrom("Customer", out problem);
        Assert.Contains("Customer", problem);
    }

    // ------------------------------------------------------------------ the place of a cell

    private static OcrWord Word(string text, int x, int y, int width, int height = 12) => new(text, new PixelRect(x, y, width, height));

    /// <summary>A table at 100, 50: headings, then rows 20 pixels apart; numbers stand at the right of their column. Row 3 is empty.</summary>
    private static IReadOnlyList<OcrLine> Table() => new[]
    {
        new OcrLine(new[] { Word("Customer", 106, 54, 60), Word("Date", 256, 55, 30), Word("Amount", 402, 54, 50), Word("due", 456, 54, 24) }),
        new OcrLine(new[] { Word("Example", 106, 74, 50), Word("Ltd", 160, 74, 20), Word("12.05.", 256, 74, 40), Word("1,250.00", 420, 74, 60) }),
        new OcrLine(new[] { Word("Sample", 106, 94, 48), Word("13.05.", 256, 94, 40) }),
        new OcrLine(new[] { Word("80.00", 440, 95, 40) }), // the same line, read as another one
        new OcrLine(new[] { Word("Other", 106, 134, 40), Word("5.00", 448, 134, 32) }),
    };

    private static readonly PixelRect Around = new(100, 50, 400, 300);

    [Theory]
    [InlineData(120, 80, "row 1, column Customer")]
    [InlineData(200, 98, "row 2, column Customer")]
    [InlineData(450, 80, "row 1, column Amount due")]
    [InlineData(270, 121, "row 3, column Date")] // nothing stands there
    [InlineData(460, 140, "row 4, column Amount due")]
    [InlineData(270, 201, "row 7, column Date")]
    [InlineData(420, 58, "the heading of column Amount due")]
    public void The_place_of_a_cell_is_found_from_the_words_on_the_screen(int x, int y, string words) =>
        Assert.Equal(words, TableReader.CellAt(Around, new PixelPoint(x, y), new TableNaming(), Table())?.Words);

    [Fact]
    public void Measures_given_by_the_user_are_used_without_reading()
    {
        var naming = new TableNaming { Headings = 24, Rows = 20, Columns = new[] { new TableColumn("Customer", 150), new TableColumn("Date", 150) } };
        Assert.True(naming.Measured);
        TableCell? At(int x, int y, double scale = 1) => TableReader.CellAt(new PixelRect(0, 0, 800, 600), new PixelPoint(x, y), naming, Array.Empty<OcrLine>(), scale);
        Assert.Equal("row 1, column Customer", At(20, 30)?.Words);
        Assert.Equal("row 3, column Date", At(160, 64)?.Words);
        Assert.Equal("row 3, column 3", At(700, 64)?.Words);
        Assert.Equal("the heading of column Date", At(299, 10)?.Words);
        Assert.Equal("row 1, column Customer", At(280, 60, 2)?.Words); // a screenshot with two pixels for each one
        Assert.Null(At(900, 10));
        // A table that cannot be read has no place.
        Assert.Null(TableReader.CellAt(Around, new PixelPoint(120, 80), new TableNaming(), Array.Empty<OcrLine>()));
        // Only the part down to the click is read.
        Assert.Equal(new PixelRect(100, 50, 400, 230), TableReader.AreaFor(Around, new PixelPoint(120, 200)));
    }

    [Fact]
    public void Tables_are_known_by_their_kind_or_by_what_the_user_says()
    {
        var naming = new TableNaming { Controls = new[] { "lstOrders", "Sheet" } };
        Assert.True(naming.Covers("1001", "ExampleGridWindow", null));
        Assert.True(naming.Covers("LSTORDERS", "Panel", null));
        Assert.True(naming.Covers(null, "sheet", null));
        Assert.False(naming.Covers("1002", "Panel", "Orders"));
        Assert.False(naming.Covers(null, null, null));
    }

    // ------------------------------------------------------------------ while recording

    private sealed class Reader : ITextRecognizer
    {
        public IReadOnlyList<OcrLine> Lines = Array.Empty<OcrLine>();
        public PixelRect? Asked;
        public bool IsAvailable => true;
        public Task<IReadOnlyList<OcrLine>> RecognizeAsync(string imagePath, CancellationToken cancellationToken = default) => Task.FromResult(Lines);
        public Task<IReadOnlyList<OcrLine>> RecognizeAsync(string imagePath, PixelRect area, CancellationToken cancellationToken = default)
        {
            Asked = area;
            return Task.FromResult(Lines);
        }
    }

    private async Task<RecordingSession> RecordAsync(NamingProfile? own, Action<FakeInputRun> input, Func<UiElementInfo>? element = null, Reader? reader = null, RecordingOptions? options = null, string process = "editor.exe")
    {
        var inputs = new FakeInputService();
        var settings = new InMemorySettingsService();
        if (options is not null) Assert.Empty(settings.TryUpdate(new RecorderSettings { Recording = options }));
        var inspector = new FakeInspector();
        if (element is not null) inspector.Handler = _ => Task.FromResult(element());
        var service = new RecordingService(inputs, new FakeWindows { Context = new WindowContext("Untitled - Example Editor", process, "Example Editor") }, inspector, new FakeCapture(), new ClickTrail.Windows.WicPngEncoder(),
            new FileRecordingStore(Path.Combine(_dir.Path, Guid.NewGuid().ToString("N"))), settings, new FakeClock(), textRecognizer: reader, naming: () => new StepNaming(own is null ? Array.Empty<NamingProfile>() : new[] { own }));
        try
        {
            await service.StartAsync();
            input(inputs.Current);
            return await service.StopAsync();
        }
        finally { await service.ShutdownAsync(); }
    }

    private static void Press(FakeInputRun run, params int[] keys)
    {
        foreach (var key in keys) run.Send(RawInputKind.KeyDown, vk: key);
        foreach (var key in keys.Reverse()) run.Send(RawInputKind.KeyUp, vk: key);
    }

    [Fact]
    public async Task A_recording_says_what_its_shortcuts_do()
    {
        var session = await RecordAsync(Orders, run => { Press(run, VK_LCONTROL, 'S'); Press(run, VK_LCONTROL, 'B'); Press(run, '1'); Press(run, VK_LCONTROL, 'F'); Press(run, 'X'); });
        Assert.Equal(new[] { ("Ctrl+S", "send the order"), ("Ctrl+B, 1", "open the first book"), ("Ctrl+F", "find something") }, session.Steps.Select(s => (s.KeyChord!, s.Command!)));
        Assert.Equal("User pressed Ctrl+S to send the order in Example Editor", session.Steps[0].Description);

        // Turned off: only the keys.
        session = await RecordAsync(Orders, run => Press(run, VK_LCONTROL, 'S'), options: new RecordingOptions { NameShortcuts = false });
        Assert.Equal("User pressed Ctrl+S in Example Editor", Assert.Single(session.Steps).Description);
    }

    [Fact]
    public async Task Controls_have_the_names_their_user_gave_them_and_their_ids_can_be_noted()
    {
        var field = new UiElementInfo(null, "edit", new PixelRect(4, 4, 30, 12), TargetNamePolicy.EditableNote, Id: "Text1", Kind: "ExampleTextBox");
        var session = await RecordAsync(Orders with { Tables = null }, run => run.RightClick(10, 10), () => field);
        var step = Assert.Single(session.Steps);
        Assert.Equal("User right-clicked “Customer number” in Example Editor", step.Description);
        Assert.Null(step.InspectionNote);
        Assert.Equal("Text1 (ExampleTextBox)", step.TargetId);
        Assert.Contains(StepDetails.For(step, step.Timestamp), d => d is ("Element id", "Text1 (ExampleTextBox)"));

        // Ids are noted only where the user asked for them.
        session = await RecordAsync(null, run => run.RightClick(10, 10), () => field);
        step = Assert.Single(session.Steps);
        Assert.Null(step.TargetId);
        Assert.Null(step.TargetName);
        Assert.Equal(TargetNamePolicy.EditableNote, step.InspectionNote);
    }

    [Fact]
    public async Task Cells_are_named_by_their_place_and_never_by_what_stands_in_them()
    {
        // A table that can be asked.
        var cell = new UiElementInfo("1,250.00", "data item", new PixelRect(4, 4, 30, 12), Path: "in “Orders”", Cell: new TableCell(3, 2, "Amount"));
        var session = await RecordAsync(Orders, run => run.RightClick(10, 10), () => cell);
        Assert.Equal("User right-clicked “row 3, column Amount” in “Orders” in Example Editor", Assert.Single(session.Steps).Description);
        // Without own names for the program the cell keeps its name.
        session = await RecordAsync(null, run => run.RightClick(10, 10), () => cell);
        Assert.Contains("“1,250.00”", Assert.Single(session.Steps).Description);

        // A table that says nothing: its words are read, down to the click.
        var silent = new UiElementInfo("Grid1", "pane", new PixelRect(0, 0, 60, 48), Kind: "ExampleGridWindow");
        var reader = new Reader
        {
            Lines = new[]
            {
                new OcrLine(new[] { Word("Name", 2, 1, 14, 6), Word("Sum", 40, 1, 12, 6) }), new OcrLine(new[] { Word("Example", 2, 11, 16, 6), Word("7.00", 42, 11, 10, 6) }),
                new OcrLine(new[] { Word("Sample", 2, 21, 16, 6), Word("9.00", 42, 21, 10, 6) }),
            },
        };
        session = await RecordAsync(Orders, run => run.RightClick(45, 24), () => silent, reader);
        var step = Assert.Single(session.Steps);
        Assert.Equal("row 2, column Sum", step.TargetName);
        Assert.Equal("cell", step.TargetControlType);
        Assert.Contains("read from the screen", step.InspectionNote);
        Assert.DoesNotContain("9.00", step.Description);
        Assert.Equal(new PixelRect(0, 0, 60, 48), reader.Asked);

        // It cannot be read: the step says so and does not take the text of the cell instead.
        session = await RecordAsync(Orders, run => run.RightClick(45, 24), () => silent, new Reader { Lines = new[] { new OcrLine(new[] { Word("9.00", 42, 21, 10, 6) }) } });
        step = Assert.Single(session.Steps);
        Assert.Null(step.TargetName);
        Assert.Contains("could not be found", step.InspectionNote);

        // Measured by the user: nothing is read at all.
        reader.Asked = null;
        var measured = Orders with { Tables = new TableNaming { Headings = 10, Rows = 10, Columns = new[] { new TableColumn("Name", 30), new TableColumn("Sum", 30) } } };
        session = await RecordAsync(measured, run => run.RightClick(45, 34), () => silent, reader);
        Assert.Equal("row 3, column Sum", Assert.Single(session.Steps).TargetName);
        Assert.Null(reader.Asked);
    }
}
