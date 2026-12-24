using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text;
using ClickTrail.Core.Model;
using ClickTrail.Core.Text;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>
/// The names of controls in windows that Java draws. A small Java program of these tests' own shows a window outside the screen; it needs a Java
/// kit on the computer, and without one these tests say so and end.
/// </summary>
[Collection("Java windows")]
public sealed class JavaNamesTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly List<Process> _programs = [];

    public void Dispose()
    {

        foreach (var p in _programs)
        {
            try { p.StandardInput.Close(); if (!p.WaitForExit(3000)) p.Kill(); }
            catch (Exception ex) when (ex is InvalidOperationException or IOException) { }
            p.Dispose();
        }
        _dir.Dispose();
    }

    private static string? Kit()
    {
        var files = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var places = new[] { Environment.GetEnvironmentVariable("JAVA_HOME") }.Concat(new[] { "Java", "Eclipse Adoptium", "Microsoft", "Zulu", "Amazon Corretto", @"Android\openjdk" }
            .Select(f => Path.Combine(files, f)).Where(Directory.Exists).SelectMany(Directory.GetDirectories));
        return places.FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(Path.Combine(p, "bin", "javac.exe")) && File.Exists(Path.Combine(p, "bin", JavaAccess.File)));
    }

    private const string Window = """
        import java.awt.*;
        import java.awt.event.*;
        import java.util.*;
        import javax.swing.*;
        import javax.swing.table.*;

        public class Shown {
            static final Map<String, Component> named = new LinkedHashMap<>();
            static final String[][] cells = new String[2000][3];
            static <T extends Component> T put(String name, T c) { named.put(name, c); return c; }
            static void say(String name, Rectangle r, Component in) {
                Point p = in.getLocationOnScreen();
                double s = in.getGraphicsConfiguration().getDefaultTransform().getScaleX();
                System.out.println(name + "|" + Math.round((p.x + r.x) * s) + "|" + Math.round((p.y + r.y) * s) + "|" + Math.round(r.width * s) + "|" + Math.round(r.height * s));
            }

            public static void main(String[] args) throws Exception {
                SwingUtilities.invokeAndWait(() -> {
                    JFrame f = new JFrame("Order Desk");
                    f.setType(Window.Type.UTILITY);
                    f.setFocusableWindowState(false);
                    f.setLayout(new FlowLayout());

                    JMenuBar bar = new JMenuBar();
                    JMenu file = put("menu", new JMenu("File"));
                    file.add(new JMenuItem("Save as"));
                    bar.add(file);
                    f.setJMenuBar(bar);

                    f.add(put("button", new JButton("Book the order")));
                    f.add(put("web", new JButton("<html><b>Send</b> &amp; close</html>")));
                    f.add(put("ticked", new JCheckBox("Express", true)));
                    f.add(put("unticked", new JCheckBox("Gift", false)));
                    f.add(put("radio", new JRadioButton("Invoice", true)));

                    JLabel label = put("label", new JLabel("Customer number"));
                    JTextField field = put("field", new JTextField("what was typed", 12));
                    label.setLabelFor(field);
                    f.add(label);
                    f.add(field);
                    JLabel kind = new JLabel("Kind of order");
                    JComboBox<String> combo = put("combo", new JComboBox<>(new String[] { "Normal", "Fast" }));
                    combo.setEditable(true);
                    kind.setLabelFor(combo);
                    f.add(kind);
                    f.add(combo);
                    JLabel many = new JLabel("How many");
                    JSpinner spin = put("spin", new JSpinner(new SpinnerNumberModel(1234, 0, 9999, 1)));
                    many.setLabelFor(spin);
                    f.add(many);
                    f.add(spin);
                    JLabel remark = new JLabel("Remark:");
                    JTextArea area = put("area", new JTextArea("a remark that was typed", 2, 14));
                    remark.setLabelFor(area);
                    f.add(remark);
                    f.add(new JScrollPane(area));
                    JTextField bare = put("bare", new JTextField("typed as well", 10));
                    bare.getAccessibleContext().setAccessibleName("typed as well");
                    f.add(bare);
                    JLabel word = new JLabel("Password");
                    JPasswordField secret = put("secret", new JPasswordField("hidden", 8));
                    word.setLabelFor(secret);
                    f.add(word);
                    f.add(secret);

                    for (int r = 0; r < cells.length; r++) for (int c = 0; c < 3; c++) cells[r][c] = "R" + (r + 1) + "C" + (c + 1);
                    JTable table = put("table", new JTable(new DefaultTableModel(cells, new String[] { "Item", "Amount", "Price" })));
                    JScrollPane scroll = new JScrollPane(table);
                    scroll.setPreferredSize(new Dimension(300, 120));
                    f.add(scroll);

                    JPanel group = new JPanel();
                    group.setBorder(BorderFactory.createTitledBorder("Delivery"));
                    group.add(put("grouped", new JButton("Change")));
                    f.add(group);

                    JTree tree = put("tree", new JTree());
                    tree.expandRow(1);
                    JScrollPane trees = new JScrollPane(tree);
                    trees.setPreferredSize(new Dimension(160, 160));
                    f.add(trees);
                    JList<String> list = put("list", new JList<>(new String[] { "North", "South", "West" }));
                    f.add(list);
                    JTabbedPane tabs = put("tabs", new JTabbedPane());
                    tabs.addTab("Lines", new JLabel("all lines"));
                    tabs.addTab("Notes", new JLabel("all notes"));
                    f.add(tabs);

                    f.setSize(620, 760);
                    f.setLocation(args.length > 1 ? Integer.parseInt(args[1]) : -20000, 100);
                    f.setVisible(true);
                });
                Thread.sleep(300);
                SwingUtilities.invokeAndWait(() -> {
                    // As if the mouse had been moved over the window.
                    Window over = SwingUtilities.getWindowAncestor(named.get("table"));
                    if (args[0].equals("mouse")) over.dispatchEvent(new MouseEvent(over, MouseEvent.MOUSE_MOVED, System.currentTimeMillis(), 0, 5, 5, 0, false));
                    for (var e : named.entrySet()) say(e.getKey(), new Rectangle(0, 0, e.getValue().getWidth(), e.getValue().getHeight()), e.getValue());
                    JTable table = (JTable) named.get("table");
                    say("cell", table.getCellRect(2, 1, true), table);
                    say("heading", table.getTableHeader().getHeaderRect(1), table.getTableHeader());
                    JTable goods = new JTable(new DefaultTableModel(cells, new String[] { "Item", "Amount", "Price" }));
                    goods.scrollRectToVisible(goods.getCellRect(1500, 0, true));
                    JScrollPane below = new JScrollPane(goods);
                    below.setPreferredSize(new Dimension(300, 90));
                    JFrame f = (JFrame) SwingUtilities.getWindowAncestor(table);
                    f.add(below);
                    f.validate();
                    goods.scrollRectToVisible(goods.getCellRect(1500, 0, true));
                    say("far", goods.getCellRect(1500, 2, true), goods);
                    JTree tree = (JTree) named.get("tree");
                    say("branch", tree.getRowBounds(2), tree);
                    JList<?> list = (JList<?>) named.get("list");
                    say("item", list.getCellBounds(1, 1), list);
                    JTabbedPane tabs = (JTabbedPane) named.get("tabs");
                    say("tab", tabs.getBoundsAt(1), tabs);
                });
                System.out.println("ready");
                while (System.in.read() >= 0) { }
                System.exit(0);
            }
        }
        """;

    /// <summary>Starts the Java window; its places come back by their names.</summary>
    private Dictionary<string, PixelRect> Show(string kit, bool bridge = true, int scale = 1, bool mouse = true)
    {
        var source = Path.Combine(_dir.Path, "Shown.java");
        File.WriteAllText(source, Window, new UTF8Encoding(false));
        var start = new ProcessStartInfo(Path.Combine(kit, "bin", "java.exe")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "-Dsun.java2d.uiScale=" + scale, "-Djavax.accessibility.assistive_technologies=" + (bridge ? "com.sun.java.accessibility.AccessBridge" : ""), source, mouse ? "mouse" : "still", (-20000 / scale).ToString(CultureInfo.InvariantCulture) })
            start.ArgumentList.Add(a);
        var process = Process.Start(start)!;
        _programs.Add(process);
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.WriteLine("java: " + e.Data); };
        process.BeginErrorReadLine();
        var places = new Dictionary<string, PixelRect>();
        while (process.StandardOutput.ReadLine() is { } line && line != "ready")
        {
            var parts = line.Split('|');
            var n = parts.Skip(1).Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();
            places[parts[0]] = new PixelRect(n[0], n[1], n[2], n[3]);
        }
        Assert.True(places.Count > 15, "the Java window did not come up");
        process.Refresh();
        return places;
    }

    private static PixelPoint Middle(PixelRect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public void Controls_of_a_Java_window_are_named_like_those_of_other_programs(bool mouse, int scale)
    {
        // Until the mouse has moved over one of its windows, Java does not say what is at a point, and the controls are gone through one by one.
        if (Kit() is not { } kit) { output.WriteLine("There is no Java kit on this computer: not tried."); return; }
        var places = Show(kit, scale: scale, mouse: mouse);
        var window = _programs[^1].MainWindowHandle;
        Assert.True(window != IntPtr.Zero && JavaNames.IsJava(window));
        using var names = new JavaNames(Helper);
        var clock = Stopwatch.StartNew();
        string Told(string at)
        {
            var (info, note) = names.At(window, Middle(places[at]));
            Assert.True(info is not null, at + ": " + (note ?? "nothing"));
            return $"{info.Name ?? "-"} ({info.ControlType}){(info.Path is null ? "" : " " + info.Path)}{(info.State is null ? "" : " " + info.State)}{(info.Cell is null ? "" : " " + info.Cell.Words)}{(info.IsPassword ? " secret" : "")}";
        }
        var first = Told("button");
        output.WriteLine($"first answer after {clock.ElapsedMilliseconds} ms");
        Assert.Equal("Book the order (button)", first);
        clock.Restart();
        Assert.Equal("Send & close (button)", Told("web"));
        Assert.Equal("File (menu item)", Told("menu"));
        Assert.Equal("Express (check box) checked", Told("ticked"));
        Assert.Equal("Gift (check box) not checked", Told("unticked"));
        Assert.Equal("Invoice (radio button) selected", Told("radio"));
        Assert.Equal("Customer number (text)", Told("label"));
        // A field is called by its label; what stands in it is never told, not even as its name.
        Assert.Equal("Customer number (edit)", Told("field"));
        Assert.Equal("Kind of order (edit)", Told("combo"));
        Assert.Equal("How many (edit)", Told("spin"));
        Assert.Equal("Remark: (edit)", Told("area"));
        Assert.Equal("- (edit)", Told("bare"));
        Assert.Equal("Password (edit) secret", Told("secret"));
        Assert.Equal(mouse ? "R3C2 (text) row 3, column Amount" : "- (table)", Told("cell"));
        Assert.Equal(mouse ? "R1501C3 (text) row 1501, column Price" : "- (table)", Told("far"));
        Assert.Equal(mouse ? "Amount (text)" : "- (pane)", Told("heading"));
        Assert.Equal("Change (button) in “Delivery”", Told("grouped"));
        Assert.Equal("blue (tree item) JTree › colors › blue", Told("branch"));   // the sample tree calls its root so
        Assert.Equal("South (list item)", Told("item"));
        Assert.Equal("Notes (tab item)", Told("tab"));
        output.WriteLine($"19 more after {clock.ElapsedMilliseconds} ms");

        // The place is that of the control itself, so the picture can be marked.
        var bounds = names.At(window, Middle(places["button"])).Info!.Bounds!.Value;
        Assert.Equal(places["button"], bounds);
        if (mouse)
        {
            Assert.Null(names.At(window, Middle(places["heading"])).Info!.Bounds);
            Assert.Equal(places["cell"].Y, names.At(window, Middle(places["cell"])).Info!.Bounds!.Value.Y);
        }
        // Such a window is known by its kind; its title bar belongs to the system, and a point outside to nobody.
        Assert.Equal(window, JavaNames.WindowAt(Middle(places["button"])));
        Assert.Equal(IntPtr.Zero, JavaNames.WindowAt(new PixelPoint(places["menu"].X + 60, places["menu"].Y - 8)));
        Assert.Null(names.At(window, new PixelPoint(-19000, 9000)).Info?.Name);
    }

    [Fact]
    public void The_helper_gets_ready_when_a_recording_begins_and_a_late_answer_is_not_taken_for_another()
    {
        if (Kit() is not { } kit) { output.WriteLine("There is no Java kit on this computer: not tried."); return; }
        var places = Show(kit);
        int started = 0;
        using var names = new JavaNames(() => { started++; return Helper(); });
        names.GetReady();
        names.GetReady();
        Assert.Equal(1, started);
        // The answer to the first question has not been fetched; it says nothing about this one.
        Assert.Equal("Book the order", names.At(_programs[^1].MainWindowHandle, Middle(places["button"])).Info?.Name);
        Assert.Equal("Express", names.At(_programs[^1].MainWindowHandle, Middle(places["ticked"])).Info?.Name);
        Assert.Equal(1, started);
    }

    [Fact]
    public void A_Java_program_whose_bridge_is_off_is_told_as_such()
    {
        if (Kit() is not { } kit) { output.WriteLine("There is no Java kit on this computer: not tried."); return; }
        var places = Show(kit, bridge: false);
        using var names = new JavaNames(Helper);
        Assert.Equal((null, JavaNames.OffNote), names.At(_programs[^1].MainWindowHandle, Middle(places["button"])));
    }

    /// <summary>The helper on a thread of this process, with pipes as between two programs; or ClickTrail itself, when its program file is named.</summary>
    private static (TextWriter, TextReader, Action)? Helper()
    {
        if (Environment.GetEnvironmentVariable("CT_PROGRAM") is { Length: > 0 } program) return Helpers.Start(program, JavaNames.Command);
        var asks = new AnonymousPipeServerStream(PipeDirection.Out);
        var answers = new AnonymousPipeServerStream(PipeDirection.In);
        var asked = new StreamReader(new AnonymousPipeClientStream(PipeDirection.In, asks.ClientSafePipeHandle), new UTF8Encoding(false));
        var told = new StreamWriter(new AnonymousPipeClientStream(PipeDirection.Out, answers.ClientSafePipeHandle), new UTF8Encoding(false));
        var helper = new Thread(() => { JavaNames.Serve(asked, told); told.Dispose(); }) { IsBackground = true };
        helper.SetApartmentState(ApartmentState.STA);
        helper.Start();
        var writer = new StreamWriter(asks, new UTF8Encoding(false));
        return (writer, new StreamReader(answers, new UTF8Encoding(false)), () => { writer.Dispose(); helper.Join(3000); });
    }

    // ------------------------------------------------------------------ without Java

    [Fact]
    public void A_helper_that_fails_is_given_up_for_a_while_and_the_recording_goes_on()
    {
        int started = 0, stopped = 0;
        // One that ends at once: its answers are over before the first.
        using (var names = new JavaNames(() => { started++; return (new StringWriter(), new StringReader(""), () => stopped++); }))
            for (int i = 0; i < 10; i++) Assert.Equal((null, null), names.At(new IntPtr(1), new PixelPoint(1, 1)));
        Assert.Equal((3, 3), (started, stopped));
        // One that says something else.
        using (var names = new JavaNames(() => (new StringWriter(), new StringReader("this is no answer"), () => { }))) Assert.Equal((null, null), names.At(new IntPtr(1), new PixelPoint(1, 1)));
        // None to start, as in this test program.
        Assert.Null(Helpers.Program);
        using (var names = new JavaNames()) Assert.Equal((null, null), names.At(new IntPtr(1), new PixelPoint(1, 1)));
    }

    [Fact]
    public void What_was_typed_does_not_become_a_name_even_when_the_helper_tells_it()
    {
        static (string? Name, string? Note, bool IsPassword) Told(string answer)
        {
            using var names = new JavaNames(() => (new StringWriter(), new StringReader("""{"number":0,"why":"nothing"}""" + "\n" + answer), () => { }));
            var info = names.At(new IntPtr(1), new PixelPoint(1, 1)).Info!;
            return (info.Name, info.Note, info.IsPassword);
        }
        Assert.Equal(("Save", null, false), Told("""{"number":1,"found":{"name":"Save","role":"button","kind":0}}"""));
        Assert.Equal((null, TargetNamePolicy.NoNameNote, false), Told("""{"number":1,"found":{"role":"button","kind":0}}"""));
        Assert.Equal((null, TargetNamePolicy.EditableNote, false), Told("""{"number":1,"found":{"role":"edit","kind":1}}"""));
        Assert.Equal((null, TargetNamePolicy.PasswordNote, true), Told("""{"number":1,"found":{"role":"edit","kind":2}}"""));
    }

    [Theory]
    [InlineData("Save", "Save")]
    [InlineData("a < b", "a < b")]
    [InlineData("<html>Save<br>all &lt;files&gt;</html>", "Save all <files>")]
    [InlineData("<HTML><body style='x'>  Two\n lines </body>", "Two lines")]
    [InlineData("<html><img src='a.png'></html>", "")]
    [InlineData("<html>cut off <b", "cut off")]
    public void A_name_written_like_a_web_page_is_told_in_plain_words(string java, string plain) => Assert.Equal(plain, JavaAccess.Plain(java));

    [Fact]
    public void With_an_administrators_rights_no_file_is_loaded_that_anybody_could_have_put_there()
    {
        var own = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Some program", "jre", "bin", JavaAccess.File);
        var shared = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Some program", "jre", "bin", JavaAccess.File);
        Assert.Equal((true, true), (JavaAccess.MayLoad(own, administrator: false), JavaAccess.MayLoad(shared, administrator: false)));
        Assert.Equal((false, true), (JavaAccess.MayLoad(own, administrator: true), JavaAccess.MayLoad(shared, administrator: true)));
        Assert.False(JavaAccess.MayLoad(Path.Combine(Path.GetDirectoryName(shared)!, "..", "..", "..", "..", "Users", "x", JavaAccess.File), administrator: true));
    }

    [Theory]
    [InlineData("push button", "button")]
    [InlineData("password text", "edit")]
    [InlineData("menu", "menu item")]
    [InlineData("slider", "slider")]
    [InlineData("root pane", "pane")]
    [InlineData("unknown", null)]
    public void What_Java_calls_a_control_is_put_into_the_words_of_steps(string java, string? word) => Assert.Equal(word, JavaAccess.Word(java));
}

[CollectionDefinition("Java windows", DisableParallelization = true)]
public sealed class JavaWindows;
