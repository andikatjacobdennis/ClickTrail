using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>
/// A made-up business program in a process of its own: a window outside the screen, and objects that answer scripts the way the desktop clients of
/// such programs do. No real client was at hand; what its members are called was taken from the maker's description.
/// </summary>
public sealed class MadeClient : IDisposable
{
    private const string Program = """
        param([string]$entry)
        $ErrorActionPreference = 'Stop'
        Add-Type -ReferencedAssemblies System.Windows.Forms, System.Drawing -TypeDefinition @'
        using System;
        using System.Collections.Generic;
        using System.Drawing;
        using System.Linq;
        using System.Runtime.InteropServices;
        using System.Runtime.InteropServices.ComTypes;
        using System.Threading;
        using System.Windows.Forms;

        [ComVisible(true), ClassInterface(ClassInterfaceType.AutoDispatch)]
        public class Items
        {
            readonly object[] all;
            public Items(params object[] all) { this.all = all; }
            public int Count { get { return all.Length; } }
            public object ElementAt(int index) { return all[index]; }
        }

        [ComVisible(true), ClassInterface(ClassInterfaceType.AutoDispatch)]
        public class Thing
        {
            public static int Asked;
            internal Rectangle Place;
            internal string Words = "", Kind, Tip = "", Explained = "", Told = "", Sub = "";
            internal Thing In, Left;
            internal bool On;
            internal string[] Titles = new string[0];
            public string Id { get; internal set; }
            public string Type { get { return Kind; } }
            public string SubType { get { if (Kind != "GuiShell") throw new MissingMemberException(); return Sub; } }
            public string Text
            {
                get
                {
                    // What was typed or chosen: nobody may ask for it.
                    if (Kind.EndsWith("TextField") || Kind == "GuiComboBox" || Sub == "TextEdit") Asked++;
                    if (Kind == "GuiPasswordField") { Asked++; throw new COMException("A password cannot be read."); }
                    return Words;
                }
            }
            public string Tooltip { get { return Tip; } }
            public string DefaultTooltip { get { return Explained; } }
            public string AccTooltip { get { return ""; } }
            public string AccDescription { get { return Told; } }
            public Items AccLabelCollection { get { return new Items(); } }
            public Thing LeftLabel { get { return Left; } }
            public bool Selected { get { return On; } }
            public Thing Parent { get { return In; } }
            public int ScreenLeft { get { return Client.Form.PointToScreen(Place.Location).X; } }
            public int ScreenTop { get { return Client.Form.PointToScreen(Place.Location).Y; } }
            public int Width { get { return Place.Width; } }
            public int Height { get { return Place.Height; } }
            public Items Columns { get { return new Items(Titles.Select(t => (object)new Column(t)).ToArray()); } }
            public Bar VerticalScrollbar { get { return new Bar(); } }
            public int Handle { get { return Client.Form.Handle.ToInt32(); } }
        }

        [ComVisible(true), ClassInterface(ClassInterfaceType.AutoDispatch)]
        public class Column { readonly string title; public Column(string title) { this.title = title; } public string Title { get { return title; } } }
        [ComVisible(true), ClassInterface(ClassInterfaceType.AutoDispatch)]
        public class Bar { public int Position { get { return 10; } } }

        [ComVisible(true), ClassInterface(ClassInterfaceType.AutoDispatch)]
        public class Told
        {
            public string Transaction { get { return "ZOR1"; } }
            public string Program { get { return "ZORDERS"; } }
            public int ScreenNumber { get { return Client.Screen; } }
            public int RoundTrips { get { return Client.Screen; } }
            public int Flushes { get { return 1; } }
            public int ResponseTime { get { return 12; } }
            public int InterpretationTime { get { return 3; } }
        }

        [ComVisible(true), ClassInterface(ClassInterfaceType.AutoDispatch)]
        public class Session
        {
            public byte Busy { get { return (byte)(Client.Busy ? 1 : 0); } }
            public bool IsActive { get { return true; } }
            public Told Info { get { return new Told(); } }
            public Items Children { get { return new Items(Client.Things[0]); } }
            public Items FindByPosition(int x, int y, [Optional] object raise)
            {
                Thread.Sleep(Client.Slow);
                Point at = Client.Form.PointToClient(new Point(x, y));
                Thing found = Client.Things.LastOrDefault(t => t.Place.Contains(at));
                if (Client.Moves) { Client.Moves = false; Client.Screen++; }
                if (found == null) { if (raise is bool && !(bool)raise) return null; throw new COMException("There is nothing."); }
                return new Items(found.Id, "");
            }
            public Thing FindById(string id, [Optional] object raise) { return Client.Things.FirstOrDefault(t => t.Id == id); }
        }

        [ComVisible(true), ClassInterface(ClassInterfaceType.AutoDispatch)]
        public class Connection { public bool DisabledByServer { get { return Client.Shut; } } public Items Children { get { return new Items(new Session()); } } }
        [ComVisible(true), ClassInterface(ClassInterfaceType.AutoDispatch)]
        public class Engine { public Items Children { get { return new Items(new Connection()); } } }
        [ComVisible(true), ClassInterface(ClassInterfaceType.AutoDispatch)]
        public class Entry { public Engine GetScriptingEngine() { Client.Begun++; return new Engine(); } }

        class Quiet : Form { protected override bool ShowWithoutActivation { get { return true; } } }

        public static class Client
        {
            public static Form Form;
            public static readonly List<Thing> Things = new List<Thing>();
            public static volatile bool Busy, Shut, Moves;
            public static volatile int Slow, Screen = 100, Begun;

            [DllImport("ole32.dll", PreserveSig = false)] static extern void GetRunningObjectTable(int reserved, out IRunningObjectTable table);
            [DllImport("ole32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void CreateItemMoniker(string between, string name, out IMoniker moniker);

            static Thing Put(string kind, string id, int x, int y, string words, Thing within = null, int width = 120)
            {
                Thing t = new Thing { Kind = kind, Id = "/app/con[0]/ses[0]/" + id, Place = new Rectangle(x, y, width, 20), Words = words, In = within };
                Things.Add(t);
                return t;
            }

            public static void Run(string entry)
            {
                Form = new Quiet { Text = "Order Desk", FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), Size = new Size(900, 700), ShowInTaskbar = false };
                Thing window = Put("GuiMainWindow", "wnd[0]", 0, 0, "Order Desk");
                window.Place = new Rectangle(0, 0, 900, 700);
                Thing area = Put("GuiUserArea", "wnd[0]/usr", 0, 40, "", window);
                area.Place = new Rectangle(0, 40, 900, 660);
                Put("GuiButton", "wnd[0]/tbar[1]/btn[8]", 10, 10, "@8X@", window).Tip = "Execute   (F8)";
                Put("GuiButton", "wnd[0]/tbar[1]/btn[9]", 140, 10, @"@0V\QCheck the order@", window);
                Put("GuiButton", "wnd[0]/usr/btnSAVE", 10, 50, "@2L@ Save order", area);
                Thing kind = Put("GuiLabel", "wnd[0]/usr/lblKIND", 10, 80, "Order type", area);
                Put("GuiCTextField", "wnd[0]/usr/ctxtKIND", 140, 80, "what was typed", area).Left = kind;
                Put("GuiTextField", "wnd[0]/usr/txtNOTE", 140, 110, "typed as well", area).Explained = "Internal note";
                Put("GuiTextField", "wnd[0]/usr/txtBARE", 140, 140, "typed again", area);
                Thing word = Put("GuiLabel", "wnd[0]/usr/lblWORD", 10, 170, "Password", area);
                Put("GuiPasswordField", "wnd[0]/usr/pwdWORD", 140, 170, "hidden", area).Left = word;
                Put("GuiCheckBox", "wnd[0]/usr/chkFAST", 10, 200, "Express", area).On = true;
                Put("GuiRadioButton", "wnd[0]/usr/radGIFT", 140, 200, "Gift", area);
                Thing land = Put("GuiLabel", "wnd[0]/usr/lblLAND", 10, 230, "Country", area);
                Put("GuiComboBox", "wnd[0]/usr/cmbLAND", 140, 230, "Norway", area).Left = land;
                Thing strip = Put("GuiTabStrip", "wnd[0]/usr/tabsHEAD", 10, 260, "", area, 400);
                Thing page = Put("GuiTab", "wnd[0]/usr/tabsHEAD/tabpT1", 10, 260, "Sales", strip);
                Thing inner = Put("GuiSimpleContainer", "wnd[0]/usr/tabsHEAD/tabpT1/ssubA", 10, 290, "", page, 400);
                Thing clerk = Put("GuiLabel", "wnd[0]/usr/tabsHEAD/tabpT1/ssubA/lblCLERK", 10, 290, "Clerk", inner);
                Put("GuiTextField", "wnd[0]/usr/tabsHEAD/tabpT1/ssubA/txtCLERK", 140, 290, "a name", inner).Left = clerk;
                Thing table = Put("GuiTableControl", "wnd[0]/usr/tblITEMS", 10, 320, "", area, 500);
                table.Place = new Rectangle(10, 320, 500, 100);
                table.Titles = new[] { "Item", "Material", "Amount" };
                Put("GuiCTextField", "wnd[0]/usr/tblITEMS/ctxtITEM-GOODS[1,2]", 140, 360, "a number", table);
                Thing grid = Put("GuiShell", "wnd[0]/usr/cntlGRID/shellcont/shell", 10, 440, "SomeClass.1", area, 500);
                grid.Sub = "GridView";
                Thing text = Put("GuiShell", "wnd[0]/usr/cntlTEXT/shellcont/shell", 10, 480, "a remark that was typed", area, 500);
                text.Sub = "TextEdit";
                text.Told = "Remark";
                Thing tree = Put("GuiShell", "wnd[0]/usr/cntlTREE/shellcont/shell", 10, 520, "SomeClass.2", area, 500);
                tree.Sub = "Tree";

                Form.Shown += delegate
                {
                    IRunningObjectTable all;
                    IMoniker name;
                    GetRunningObjectTable(0, out all);
                    CreateItemMoniker("!", entry, out name);
                    all.Register(1, new Entry(), name);
                    Point at = Form.PointToScreen(Point.Empty);
                    Say("ready|" + Form.Handle.ToInt64() + "|" + at.X + "|" + at.Y);
                    Thread reader = new Thread(Read) { IsBackground = true };
                    reader.Start();
                };
                Application.Run(Form);
            }

            static void Say(string line) { Console.Out.WriteLine(line); Console.Out.Flush(); }

            static void Read()
            {
                string line;
                while ((line = Console.In.ReadLine()) != null)
                {
                    string[] said = line.Split(' ');
                    if (said[0] == "busy") Busy = said[1] == "1";
                    if (said[0] == "shut") Shut = said[1] == "1";
                    if (said[0] == "moves") Moves = true;
                    if (said[0] == "slow") Slow = int.Parse(said[1]);
                    Say("done|" + Thing.Asked + "|" + Begun);
                }
                Environment.Exit(0);
            }
        }
        '@
        [Client]::Run($entry)
        """;

    private readonly TempDir _dir = new();
    private Process? _process;

    public string Entry { get; } = "ClickTrail-test-" + Guid.NewGuid().ToString("N");
    public IntPtr Window { get; private set; }
    private int _left, _top;

    public MadeClient() => Begin();

    public void Begin()
    {
        string file = Path.Combine(_dir.Path, "client.ps1");
        File.WriteAllText(file, Program, new UTF8Encoding(true));
        _process = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -File \"{file}\" {Entry}")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        })!;
        string line = _process.StandardOutput.ReadLine() ?? throw new InvalidOperationException(_process.StandardError.ReadToEnd());
        var said = line.Split('|');
        Assert.Equal("ready", said[0]);
        Window = new IntPtr(long.Parse(said[1], CultureInfo.InvariantCulture));
        (_left, _top) = (int.Parse(said[2], CultureInfo.InvariantCulture), int.Parse(said[3], CultureInfo.InvariantCulture));
    }

    /// <summary>Tells the program something; gives how often it was asked for what stands in a field, and how often a script began.</summary>
    public (int Values, int Begun) Say(string what)
    {
        _process!.StandardInput.WriteLine(what);
        _process.StandardInput.Flush();
        var said = _process.StandardOutput.ReadLine()!.Split('|');
        return (int.Parse(said[1], CultureInfo.InvariantCulture), int.Parse(said[2], CultureInfo.InvariantCulture));
    }

    public PixelPoint At(int x, int y) => new(_left + x, _top + y);
    public PixelRect Box(int x, int y, int width = 120, int height = 20) => new(_left + x, _top + y, width, height);

    public void End()
    {
        if (_process is not { } p) return;
        _process = null;
        try { p.StandardInput.Close(); if (!p.WaitForExit(3000)) p.Kill(); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException) { }
        p.Dispose();
    }

    public void Dispose()
    {
        End();
        _dir.Dispose();
    }
}

public sealed class ScriptedNamesTests(MadeClient client, ITestOutputHelper output) : IClassFixture<MadeClient>
{
    private ScriptedNames Names(int patience = 10_000) => new(() => ScriptedNames.Running(client.Entry), patience);

    [Fact]
    public void Buttons_fields_and_lists_are_called_as_on_the_screen_and_no_value_is_asked_for()
    {
        using var names = Names();
        var time = Stopwatch.StartNew();
        int asked = 0;
        ScriptedAnswer At(int x, int y) { asked++; return names.At(client.Window, client.At(x, y)); }
        (string?, string?, string?) Of(ScriptedAnswer a) => (a.Info?.Name, a.Info?.ControlType, a.Info?.State);

        var first = At(20, 15);
        Assert.Equal(("Execute (F8)", "button", null), Of(first));
        Assert.Equal("ZOR1 (ZORDERS 0100)", first.Transaction);
        Assert.Equal((client.Box(10, 10), "wnd[0]/tbar[1]/btn[8]", "GuiButton"), (first.Info!.Bounds!.Value, first.Info.Id, first.Info.Kind));
        Assert.Equal(("Check the order", "button", null), Of(At(150, 15)));
        Assert.Equal(("Save order", "button", null), Of(At(15, 55)));
        Assert.Equal(("Order type", "text", null), Of(At(15, 85)));
        Assert.Equal(("Express", "check box", "checked"), Of(At(15, 205)));
        Assert.Equal(("Gift", "radio button", "not selected"), Of(At(150, 205)));
        Assert.Equal(("Sales", "tab item", null), Of(At(15, 265)));

        // Of a field only what it is called, never what stands in it.
        Assert.Equal(("Order type", "edit", null), Of(At(150, 85)));
        Assert.Equal(("Internal note", "edit", null), Of(At(150, 115)));
        var bare = At(150, 145);
        Assert.Equal((null, "edit", TargetNamePolicy.EditableNote), (bare.Info!.Name, bare.Info.ControlType, bare.Info.Note));
        var word = At(150, 175);
        Assert.Equal(("Password", true, TargetNamePolicy.PasswordNote, client.Box(140, 170)), (word.Info!.Name, word.Info.IsPassword, word.Info.Note, word.Info.Bounds!.Value));
        Assert.Equal(("Country", "combo box", null), Of(At(150, 235)));
        Assert.Equal(("Remark", "document", null), Of(At(20, 485)));

        // Where it is: the page of the tabs, the place in a table that has been scrolled.
        Assert.Equal(("Clerk", "in “Sales”"), (At(150, 295).Info!.Name, At(150, 295).Info!.Path));
        var cell = At(150, 365).Info!;
        Assert.Equal(("Material", "edit", new TableCell(13, 2, "Material")), (cell.Name, cell.ControlType, cell.Cell));
        // A grid does not tell its cells: they are read from the screen, as for other programs.
        Assert.Equal((null, "table", "GridView", null), (At(20, 445).Info!.Name, At(20, 445).Info!.ControlType, At(20, 445).Info!.Kind, At(20, 445).Info!.Note));

        // The empty screen, a tree and what lies outside are left to the usual way; the transaction is known all the same.
        foreach (var (x, y) in new[] { (600, 600), (20, 525), (2000, 20) })
            Assert.Equal((null, "ZOR1 (ZORDERS 0100)", null), (At(x, y).Info, At(x, y).Transaction, At(x, y).Note));

        output.WriteLine($"{asked} questions, {time.Elapsed.TotalMilliseconds / asked:0.0} ms each.");
        Assert.Equal((0, true), (client.Say("say").Values, client.Say("say").Begun >= 1));
    }

    [Fact]
    public void A_script_begins_once_in_a_recording()
    {
        int before = client.Say("say").Begun;
        using var names = Names();
        names.GetReady();
        SpinWait.SpinUntil(() => client.Say("say").Begun > before, 5000);
        for (int i = 0; i < 5; i++) Assert.Equal("Save order", names.At(client.Window, client.At(15, 55)).Info?.Name);
        Assert.Equal(before + 1, client.Say("say").Begun);
        // After the recording nothing is kept, and the next one asks again.
        names.End();
        Assert.Equal("Save order", names.At(client.Window, client.At(15, 55)).Info?.Name);
        Assert.Equal(before + 2, client.Say("say").Begun);
    }

    [Fact]
    public void A_program_that_waits_for_its_server_is_not_asked()
    {
        using var names = Names();
        client.Say("busy 1");
        try { Assert.Equal(new ScriptedAnswer(), names.At(client.Window, client.At(15, 55))); }
        finally { client.Say("busy 0"); }
        Assert.Equal("Save order", names.At(client.Window, client.At(15, 55)).Info?.Name);
    }

    [Fact]
    public void A_name_from_the_next_screen_is_not_taken()
    {
        using var names = Names();
        client.Say("moves");
        var answer = names.At(client.Window, client.At(20, 15));
        Assert.Null(answer.Info);
        Assert.StartsWith("ZOR1 (ZORDERS 01", answer.Transaction);
        Assert.Equal("Execute (F8)", names.At(client.Window, client.At(20, 15)).Info?.Name);
    }

    [Fact]
    public void Nobody_waits_long_for_a_program_that_does_not_answer()
    {
        using var names = Names(patience: 400);
        Assert.Equal("Save order", names.At(client.Window, client.At(15, 55)).Info?.Name);
        client.Say("slow 3000");
        try
        {
            var time = Stopwatch.StartNew();
            Assert.Equal(new ScriptedAnswer(), names.At(client.Window, client.At(15, 55)));
            Assert.InRange(time.ElapsedMilliseconds, 350, 1500);
            // While it still thinks about that, it is not asked again.
            time.Restart();
            Assert.Equal(new ScriptedAnswer(), names.At(client.Window, client.At(15, 55)));
            Assert.InRange(time.ElapsedMilliseconds, 0, 200);
        }
        finally { client.Say("slow 0"); }
        Assert.True(SpinWait.SpinUntil(() => names.At(client.Window, client.At(15, 55)).Info?.Name == "Save order", 8000));
    }

    [Fact]
    public void A_menu_or_another_window_of_it_tells_only_the_transaction()
    {
        using var names = Names();
        Assert.Equal(new ScriptedAnswer(null, "ZOR1"), names.At(new IntPtr(0x10014), client.At(15, 55)) is var a ? a with { Transaction = a.Transaction?[..4] } : null);
    }

    [Fact]
    public void A_program_that_may_not_answer_says_so_and_one_that_is_started_again_is_found()
    {
        using var names = Names();
        client.Say("shut 1");
        Assert.Equal(new ScriptedAnswer(Note: ScriptedNames.OffNote), names.At(client.Window, client.At(15, 55)));
        client.Say("shut 0");
        Assert.Equal("Save order", names.At(client.Window, client.At(15, 55)).Info?.Name);

        client.End();
        Assert.Equal(new ScriptedAnswer(Note: ScriptedNames.OffNote), names.At(client.Window, client.At(15, 55)));
        client.Begin();
        Assert.Equal("Save order", names.At(client.Window, client.At(15, 55)).Info?.Name);

        using var nobody = new ScriptedNames(() => null);
        Assert.Equal(ScriptedNames.OffNote, nobody.At(client.Window, client.At(15, 55)).Note);
    }

    [Theory]
    [InlineData("Save", "Save")]
    [InlineData("@2L@ Save order", "Save order")]
    [InlineData(@"@0V\QCheck the order@", "Check the order")]
    [InlineData(@"@0V\QCheck@ All", "All")]
    [InlineData("@0V@", null)]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    [InlineData("mail@example.com", "mail@example.com")]
    public void Signs_for_icons_are_no_words(string? text, string? caption) => Assert.Equal(caption, ScriptedNames.Caption(text));

    [Fact]
    public void A_program_that_leaves_the_scaling_to_the_system_is_asked_in_its_own_pixels()
    {
        var half = new ScriptedNames.Scaling(new() { Left = 100, Top = 50, Right = 500, Bottom = 350 }, new() { Left = 200, Top = 100, Right = 1000, Bottom = 700 });
        Assert.Equal(new PixelPoint(150, 75), half.ToIts(new PixelPoint(301, 151)));
        Assert.Equal(new PixelRect(300, 150, 80, 40), half.ToReal(150, 75, 40, 20));
        var same = new ScriptedNames.Scaling(half.Real, half.Real);
        Assert.Equal((new PixelPoint(301, 151), new PixelRect(300, 150, 80, 40)), (same.ToIts(new PixelPoint(301, 151)), same.ToReal(300, 150, 80, 40)!.Value));
        Assert.Null(same.ToReal(300, 150, 0, 40));
    }

    [Fact]
    public async Task The_transaction_goes_into_projects_details_and_JSON_and_is_looked_at_for_private_things()
    {
        using var dir = new TempDir();
        var store = new FileRecordingStore(dir.Path);
        var session = SampleSessions.ThreeSteps();
        foreach (var s in session.Steps) (s.ScreenshotFile, s.ScreenshotStatus) = (null, ScreenshotStatus.NotApplicable);
        session.Steps[0].Transaction = "ZOR1 (ZORDERS 0100)";
        session.Steps[2].Transaction = "Z_KIM (Kim@Example.com\u202E 0100)";
        string path = Path.Combine(dir.Path, "order.ctrail");
        await new RecordingExporter(store).ExportAsync(new ExportRequest(session, path, ExportFormat.Project));
        using var doc = ProjectFile.Open(path);
        var steps = doc.Session.Steps;
        Assert.Equal(("ZOR1 (ZORDERS 0100)", null), (steps[0].Transaction, steps[1].Transaction));
        Assert.DoesNotContain('\u202E', steps[2].Transaction!);

        using var json = System.Text.Json.JsonDocument.Parse(ClickTrail.Export.Ai.StepsJson.Write(doc.Session, maskPrivate: true));
        var told = json.RootElement.GetProperty("steps");
        Assert.Equal("ZOR1 (ZORDERS 0100)", told[0].GetProperty("transaction").GetString());
        Assert.False(told[1].TryGetProperty("transaction", out _));
        Assert.DoesNotContain("Kim@", told[2].GetProperty("transaction").GetString());

        var found = await ClickTrail.Core.Privacy.PrivacyScanner.ScanAsync(doc.Session, store, null, new ClickTrail.Core.Settings.PrivacyOptions());
        Assert.Contains(found, f => f.StepNumber == 3 && f.Match == "Kim@Example.com");
    }

    [Fact]
    public void Only_the_clients_of_business_programs_are_asked()
    {
        Assert.True(ScriptedNames.IsClient("SAPlogon"));
        Assert.False(ScriptedNames.IsClient("notepad"));
        Assert.False(ScriptedNames.IsClient(null));
    }
}
