using System.Diagnostics;
using System.Runtime.InteropServices;
using ClickTrail.Core.Model;
using ClickTrail.Core.Text;
using static ClickTrail.Windows.Interop.NativeMethods;

namespace ClickTrail.Windows;

/// <summary>What Java told about a point of one of its windows.</summary>
/// <param name="Name">The control's own name; for a text field only the name of its label.</param>
/// <param name="Role">What it is, in the words the system uses for other programs ("button", "menu item").</param>
public sealed record JavaFound(string? Name, string? Role, PixelRect? Bounds, TargetKind Kind = TargetKind.Other, string? Path = null, string? State = null, TableCell? Cell = null);

/// <summary>
/// Reads names out of windows that are made with Java's own toolkits. Such programs draw their controls themselves, so the system knows only one
/// empty window. They tell more to the accessibility bridge that comes with Java, when it is turned on. Used on one thread only: the bridge
/// talks through window messages, and this thread has to fetch them. What stands in a text field is never asked for.
/// </summary>
internal sealed unsafe class JavaAccess : IDisposable
{
    public const string File = "WindowsAccessBridge-64.dll";

    /// <summary>At most this many controls are asked about for one point.</summary>
    private const int MostAsked = 1500;


    private readonly IntPtr _library;
    private readonly delegate* unmanaged<IntPtr, int> _isJavaWindow;
    private readonly delegate* unmanaged<IntPtr, int*, long*, int> _fromWindow;
    private readonly delegate* unmanaged<int, long, int, int, long*, int> _at;
    private readonly delegate* unmanaged<int, long, Info*, int> _info;
    private readonly delegate* unmanaged<int, long, int, long> _child;
    private readonly delegate* unmanaged<int, long, long> _parent;
    private readonly delegate* unmanaged<int, long, Relations*, int> _relations;
    private readonly delegate* unmanaged<int, long, Table*, int> _table, _headings;
    private readonly delegate* unmanaged<int, long, int, int, Cell*, int> _cell;
    private readonly delegate* unmanaged<int, long, void> _release;
    private readonly List<(int Machine, long Object)> _held = [];
    private int _asked;

    /// <summary>Loads the bridge from a file. Throws when it is not one.</summary>
    public JavaAccess(string file)
    {
        _library = NativeLibrary.Load(file);
        IntPtr Of(string name) => NativeLibrary.GetExport(_library, name);
        _isJavaWindow = (delegate* unmanaged<IntPtr, int>)Of("isJavaWindow");
        _fromWindow = (delegate* unmanaged<IntPtr, int*, long*, int>)Of("getAccessibleContextFromHWND");
        _at = (delegate* unmanaged<int, long, int, int, long*, int>)Of("getAccessibleContextAt");
        _info = (delegate* unmanaged<int, long, Info*, int>)Of("getAccessibleContextInfo");
        _child = (delegate* unmanaged<int, long, int, long>)Of("getAccessibleChildFromContext");
        _parent = (delegate* unmanaged<int, long, long>)Of("getAccessibleParentFromContext");
        _relations = (delegate* unmanaged<int, long, Relations*, int>)Of("getAccessibleRelationSet");
        _table = (delegate* unmanaged<int, long, Table*, int>)Of("getAccessibleTableInfo");
        _headings = (delegate* unmanaged<int, long, Table*, int>)Of("getAccessibleTableColumnHeader");
        _cell = (delegate* unmanaged<int, long, int, int, Cell*, int>)Of("getAccessibleTableCellInfo");
        _release = (delegate* unmanaged<int, long, void>)Of("releaseJavaObject");
        ((delegate* unmanaged<void>)Of("Windows_run"))();
    }

    /// <summary>Where the bridge is: with the system, or with the Java that the program itself runs on. Null when there is none that may be used.</summary>
    public static string? FileFor(int process)
    {
        var known = Path.Combine(Environment.SystemDirectory, File);
        if (System.IO.File.Exists(known)) return known;
        try
        {
            using var program = Process.GetProcessById(process);
            foreach (ProcessModule module in program.Modules)
                using (module)
                    if (string.Equals(module.ModuleName, "jvm.dll", StringComparison.OrdinalIgnoreCase)
                        && Path.GetDirectoryName(Path.GetDirectoryName(module.FileName)) is { } folder && Path.Combine(folder, File) is var beside && System.IO.File.Exists(beside) && MayLoad(beside)) return beside;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        return null;
    }

    /// <summary>With an administrator's rights only a file is loaded that nobody without them can have put there.</summary>
    internal static bool MayLoad(string file, bool? administrator = null) => !(administrator ?? Environment.IsPrivilegedProcess)
        || new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }.Select(Environment.GetFolderPath)
            .Any(f => f.Length > 0 && Path.GetFullPath(file).StartsWith(f + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether Java knows the window. It takes a moment after the start until Java's programs have answered.</summary>
    public bool Knows(IntPtr window, TimeSpan patience)
    {
        long start = Stopwatch.GetTimestamp();
        while (true)
        {
            FetchMessages();
            if (_isJavaWindow(window) != 0) return true;
            if (Stopwatch.GetElapsedTime(start) > patience) return false;
            Thread.Sleep(15);
        }
    }

    /// <summary>What is at a point of the screen in a Java window; null when nothing can be told.</summary>
    public JavaFound? At(IntPtr window, PixelPoint point)
    {
        _asked = 0;
        try
        {
            int machine;
            long root, found = 0;
            if (_fromWindow(window, &machine, &root) == 0 || root == 0) return null;
            Hold(machine, root);
            // Java knows what is at a point once it has seen the mouse move over one of its windows. Until then the controls are gone through from the outside in.
            // The headings of a table have no real place, so an answer without one counts too.
            if (_at(machine, root, point.X, point.Y, &found) == 0 || found == 0 || Ask(machine, Hold(machine, found)) is not { } told || told.Bounds.Width > 0 && told.Bounds.Height > 0 && !Holds(told, point))
            {
                if (!Holds(Ask(machine, root), point)) return null;
                found = root;
            }
            return Tell(machine, Inside(machine, found, point));
        }
        finally
        {
            foreach (var (machine, held) in _held) _release(machine, held);
            _held.Clear();
        }
    }

    private long Hold(int machine, long found)
    {
        if (found != 0) _held.Add((machine, found));
        return found;
    }

    private sealed record Told(string Name, string Role, string States, PixelRect Bounds, int Index, int Children)
    {
        public bool Has(string state) => (", " + States.Replace(",", ", ", StringComparison.Ordinal) + ",").Contains(" " + state + ",", StringComparison.Ordinal);
        public bool IsText => Role is "text" or "password text" or "paragraph" or "editor pane" or "terminal" or "date editor" or "editbar";
    }

    private Told? Ask(int machine, long thing)
    {
        if (thing == 0 || ++_asked > MostAsked) return null;
        Info info;
        if (_info(machine, thing, &info) == 0) return null;
        return new Told(Plain(Read(info.Name, 1024)), Read(info.RoleEnglish, 256), Read(info.StatesEnglish, 256), new PixelRect(info.X, info.Y, Math.Max(0, info.Width), Math.Max(0, info.Height)), info.IndexInParent, info.Children);
    }

    /// <summary>The words of a name: Java's controls can be written in the language of web pages ("&lt;html&gt;&lt;b&gt;Save&lt;/b&gt;").</summary>
    internal static string Plain(string name) => !name.TrimStart().StartsWith("<html", StringComparison.OrdinalIgnoreCase) ? name
        : string.Join(' ', System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(name, "<[^>]*>?", " ")).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Read(char* text, int most)
    {
        int length = 0;
        while (length < most && text[length] != '\0') length++;
        return new string(text, 0, length);
    }

    private static bool Holds(Told? thing, PixelPoint p) =>
        thing is { Bounds: var b } && b.Width > 0 && b.Height > 0 && p.X >= b.X && p.Y >= b.Y && p.X < b.X + b.Width && p.Y < b.Y + b.Height;


    /// <summary>The innermost control at a point. The first of several is the one in front.</summary>
    private long Inside(int machine, long thing, PixelPoint point)
    {
        var told = Ask(machine, thing);
        for (int depth = 0; told is not null && depth < 60; depth++)
        {
            var (next, about) = (0L, (Told?)null);
            if (told.Role == "table") return thing;   // the bridge does not tell the places of its cells
            if (told.Role == "tree") (next, about) = BranchAt(machine, thing, told.Children, point);
            else if (told.Role is "list" && told.Children > 40) (next, about) = RowAt(machine, thing, told.Children, point);
            else
                for (int i = 0; i < told.Children && next == 0 && _asked < MostAsked; i++)
                {
                    long child = Hold(machine, _child(machine, thing, i));
                    var its = Ask(machine, child);
                    if (its is not null && its.Has("showing") && Holds(its, point)) (next, about) = (child, its);
                }
            if (next == 0) return thing;
            (thing, told) = (next, about);
        }
        return thing;
    }

    /// <summary>The branch of a tree at a height. What belongs to a branch stands below it, not inside it.</summary>
    private (long, Told?) BranchAt(int machine, long above, int count, PixelPoint point)
    {
        for (int depth = 0; depth < 60; depth++)
        {
            (long Thing, Told? Told) last = default;
            for (int low = 0, high = count - 1; low <= high;)
            {
                int middle = (low + high) / 2;
                long child = Hold(machine, _child(machine, above, middle));
                if (Ask(machine, child) is not { Bounds.Height: > 0 } told) return default;
                if (told.Bounds.Y <= point.Y) (last, low) = ((child, told), middle + 1);
                else high = middle - 1;
            }
            if (last.Told is not { } nearest) return default;
            if (point.Y < nearest.Bounds.Y + nearest.Bounds.Height) return Holds(nearest, point) ? last : default;
            if (!nearest.Has("expanded")) return default;
            (above, count) = (last.Thing, nearest.Children);
        }
        return default;
    }

    /// <summary>The row of a long list at a height, found by halves.</summary>
    private (long, Told?) RowAt(int machine, long list, int count, PixelPoint point)
    {
        for (int low = 0, high = count - 1; low <= high;)
        {
            int middle = (low + high) / 2;
            long row = Hold(machine, _child(machine, list, middle));
            if (Ask(machine, row) is not { Bounds.Height: > 0 } told) return default;
            if (point.Y < told.Bounds.Y) high = middle - 1;
            else if (point.Y >= told.Bounds.Y + told.Bounds.Height) low = middle + 1;
            else return Holds(told, point) ? (row, told) : default;
        }
        return default;
    }

    private JavaFound? Tell(int machine, long thing)
    {
        if (Ask(machine, thing) is not { } told) return null;
        var kind = told.Role == "password text" ? TargetKind.Password : told.IsText ? TargetKind.Editable : TargetKind.Other;
        var above = new List<(long Thing, Told Told)>();
        for (long up = Hold(machine, _parent(machine, thing)); up != 0 && above.Count < 14 && Ask(machine, up) is { } parent; up = Hold(machine, _parent(machine, up))) above.Add((up, parent));
        // What a field is called is taken from its label alone: a program may give what was typed as the field's own name.
        string? name = kind == TargetKind.Other ? told.Name : Label(machine, thing, told.Name.Trim(), above);
        string? inside = above.Count > 0 ? above[0].Told.Role : null;
        bool inTree = inside is "tree" || inside is "label" && above.Any(a => a.Told.Role == "tree");
        string? role = inTree ? "tree item" : inside is "list" && told.Role is "label" or "list item" ? "list item" : Word(told.Role);

        string? state = told.Role switch
        {
            "check box" or "toggle button" or "check menu item" => told.Has("checked") ? "checked" : "not checked",
            "radio button" or "radio menu item" => told.Has("checked") || told.Has("selected") ? "selected" : "not selected",
            _ => null,
        };
        string? path = null;
        if (kind == TargetKind.Other && !string.IsNullOrWhiteSpace(name))
        {
            // The menus or branches above it, from the outside in; for others the named group, list or tab they are in.
            bool menu = told.Role is "menu item" or "menu" or "check menu item" or "radio menu item" || above.Any(a => a.Told.Role == "popup menu");
            var chain = above.TakeWhile(a => a.Told.Role is not ("tree" or "menu bar")).Where(a => (menu && a.Told.Role == "menu" || inTree && a.Told.Role == "label") && a.Told.Name.Trim().Length > 0)
                .Select(a => a.Told.Name.Trim()).Reverse().ToList();
            if (chain.Count > 0) path = string.Join(" › ", chain.Append(name.Trim()));
            else if (above.TakeWhile(a => a.Told.Role is not ("frame" or "dialog" or "window" or "internal frame")).FirstOrDefault(a => a.Told.Name.Trim().Length > 0 && a.Told.Name.Trim() != name.Trim()
                && a.Told.Role is "list" or "tree" or "table" or "page tab" or "panel" or "tool bar" or "group box") is { Told.Name: { } container }) path = "in “" + container.Trim() + "”";
        }
        return new JavaFound(string.IsNullOrWhiteSpace(name) ? null : name, role, told.Bounds.Width > 0 && told.Bounds.Height > 0 ? told.Bounds : null, kind, path, state,
            inside == "table" ? CellOf(machine, above[0].Thing, told.Index) : null);
    }

    /// <summary>
    /// The words of the label that belongs to a field. Some programs name the label at the field. Java's usual toolkit does not: it gives the label's
    /// words as the field's own name, so that name counts only when a label near the field really says it.
    /// </summary>
    private string? Label(int machine, long field, string own, List<(long Thing, Told Told)> above)
    {
        Relations found;
        string? label = null;
        if (_relations(machine, field, &found) != 0)
        {
            var each = (Relation*)found.First;
            for (int r = 0; r < Math.Min(found.Count, 5); r++)
                for (int t = 0; t < Math.Min(each[r].Count, 25); t++)
                {
                    long target = Hold(machine, each[r].Targets[t]);
                    if (label is null && Read(each[r].Key, 256) == "labeledBy") label = Ask(machine, target)?.Name;
                }
        }
        if (!string.IsNullOrWhiteSpace(label)) return label;
        // The field inside a list to choose from or beside small arrows is called like the whole.
        if (above.Take(2).FirstOrDefault(a => a.Told.Role is "combo box" or "spinbox").Told is { } whole && whole.Name.Trim().Length > 0) return whole.Name;
        if (own.Length == 0) return null;
        foreach (var (around, about) in above.Take(5))
            for (int i = 0; i < Math.Min(about.Children, 200); i++)
                if (Ask(machine, Hold(machine, _child(machine, around, i))) is { Role: "label" } near && near.Name.Trim() == own) return near.Name;
        return null;
    }

    private TableCell? CellOf(int machine, long thing, int index)
    {
        Table table;
        if (index < 0 || _table(machine, thing, &table) == 0) return null;
        Hold(machine, table.Accessible);
        Hold(machine, table.Itself);
        if (table.Columns < 1) return null;
        int column = index % table.Columns;
        string? heading = null;
        Table head;
        Cell cell;
        if (_headings(machine, thing, &head) != 0 && Hold(machine, head.Itself) != 0)
        {
            Hold(machine, head.Accessible);
            if (_cell(machine, head.Itself, 0, column, &cell) != 0) heading = Ask(machine, Hold(machine, cell.Itself))?.Name;
        }
        return new TableCell(index / table.Columns + 1, column + 1, string.IsNullOrWhiteSpace(heading) ? null : heading);
    }

    /// <summary>What Java calls a control, in the words that steps use for the controls of other programs.</summary>
    internal static string? Word(string role) => role switch
    {
        "push button" or "toggle button" => "button",
        "text" or "password text" or "date editor" or "editbar" => "edit",
        "paragraph" or "editor pane" or "terminal" => "document",
        "label" or "header" or "footer" => "text",
        "menu" or "check menu item" or "radio menu item" => "menu item",
        "page tab" => "tab item",
        "page tab list" => "tab",
        "hyperlink" => "link",
        "icon" or "desktop icon" => "image",
        "spinbox" => "spinner",
        "frame" or "dialog" or "internal frame" or "option pane" or "file chooser" or "color chooser" => "window",
        "group box" => "group",
        "panel" or "root pane" or "layered pane" or "glass pane" or "scroll pane" or "viewport" or "split pane" or "canvas" or "filler" or "desktop pane" or "window" or "directory pane" => "pane",
        "" or "unknown" => null,
        _ => role,
    };

    /// <summary>Hands on the messages of this thread's windows: Java answers with some.</summary>
    private static void FetchMessages()
    {
        while (PeekMessage(out var message, IntPtr.Zero, 0, 0, 1)) { TranslateMessage(ref message); DispatchMessage(ref message); }
    }

    /// <summary>Waits until an event is set, and fetches messages meanwhile.</summary>
    public static void Wait(WaitHandle until, int milliseconds)
    {
        long start = Stopwatch.GetTimestamp();
        while (true)
        {
            FetchMessages();
            int left = milliseconds - (int)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (left <= 0) return;
            var handle = until.SafeWaitHandle.DangerousGetHandle();
            // Everything that can be in the queue; 0 says that the event is set, 1 that a message came.
            if (MsgWaitForMultipleObjects(1, &handle, false, (uint)left, 0x04FF) != 1) return;
        }
    }

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG message);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DispatchMessage(ref MSG message);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint MsgWaitForMultipleObjects(uint count, IntPtr* handles, [MarshalAs(UnmanagedType.Bool)] bool all, uint milliseconds, uint wake);

    public void Dispose() => NativeLibrary.Free(_library);

    // ------------------------------------------------------------------ what the bridge writes

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Info
    {
        public fixed char Name[1024];
        public fixed char Description[1024];
        public fixed char Role[256];
        public fixed char RoleEnglish[256];
        public fixed char States[256];
        public fixed char StatesEnglish[256];
        public int IndexInParent, Children, X, Y, Width, Height;
        public int IsComponent, HasActions, HasSelection, HasText, Others;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Table { public long Caption, Summary; public int Rows, Columns; public long Accessible, Itself; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Cell { public long Itself; public int Index, Row, Column, RowExtent, ColumnExtent; public byte IsSelected; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Relation { public fixed char Key[256]; public int Count; public fixed long Targets[25]; }

    [StructLayout(LayoutKind.Explicit, Size = 8 + 5 * (512 + 8 + 25 * 8))]
    private struct Relations { [FieldOffset(0)] public int Count; [FieldOffset(8)] public fixed byte First[5 * (512 + 8 + 25 * 8)]; }
}
