using System.Runtime.InteropServices;
using System.Text;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using static ClickTrail.Windows.Interop.NativeMethods;

namespace ClickTrail.Windows;

/// <summary>A window of a program that can be seen now.</summary>
/// <param name="Main">The window it belongs to: itself, or for a dialog the window it was opened from.</param>
/// <param name="Stands">It stands by itself, with a title and a place of its own; false for menus, lists that drop down, tips and small tool windows.</param>
/// <param name="Above">It is kept above all other windows.</param>
internal readonly record struct ProgramWindow(IntPtr Handle, PixelRect Bounds, IntPtr Main, bool Stands, bool Above = false);

/// <summary>Finds a program by its name: its processes, and its windows from front to back.</summary>
internal static class RunningPrograms
{
    /// <summary>
    /// The process to listen to: the first of the program's own, which started the others. When it runs more than once, the one
    /// with a window. Null when it does not run.
    /// </summary>
    public static int? Find(string name)
    {
        var wanted = ProgramNames.Normalize(name);
        var (found, parents) = (new List<int>(), new Dictionary<int, int>());
        foreach (var (id, parent, exe) in Processes())
            if (id != Environment.ProcessId && ProgramNames.Normalize(exe) == wanted) { found.Add(id); parents[id] = parent; }
        if (found.Count == 0) return null;
        int First(int id)
        {
            for (int k = 0; k < 20 && parents.TryGetValue(id, out int parent) && parents.ContainsKey(parent) && parent != id; k++) id = parent;
            return id;
        }
        var window = Windows(wanted).FirstOrDefault();
        if (window.Handle != IntPtr.Zero && GetWindowThreadProcessId(window.Handle, out int owner) != 0 && parents.ContainsKey(owner)) return First(owner);
        return First(found[0]);
    }

    private static IEnumerable<(int Id, int Parent, string Exe)> Processes()
    {
        var list = new List<(int, int, string)>();
        var all = CreateToolhelp32Snapshot(2, 0);
        if (all == new IntPtr(-1)) return list;
        try
        {
            var entry = new ProcessEntry { Size = Marshal.SizeOf<ProcessEntry>() };
            for (bool more = Process32FirstW(all, ref entry); more; more = Process32NextW(all, ref entry)) list.Add((entry.Id, entry.Parent, entry.Exe));
        }
        finally { CloseHandle(all); }
        return list;
    }

    /// <summary>The program's windows that can be seen, from front to back; never ClickTrail's own.</summary>
    public static IReadOnlyList<ProgramWindow> Windows(string name)
    {
        var wanted = ProgramNames.Normalize(name);
        return Windows(process => process != Environment.ProcessId && ProgramNames.Normalize(ProcessNames.Of(process)) == wanted);
    }

    internal static IReadOnlyList<ProgramWindow> Windows(Func<int, bool> isWanted)
    {
        var list = new List<ProgramWindow>();
        var known = new Dictionary<int, bool>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
            int process = OwnerOf(hwnd);
            if (!known.TryGetValue(process, out bool mine)) known[process] = mine = isWanted(process);
            if (!mine || Cloaked(hwnd) || Bounds(hwnd) is not { IsEmpty: false } bounds) return true;
            var main = GetAncestor(hwnd, 3);
            list.Add(new(hwnd, bounds, main == IntPtr.Zero ? hwnd : main, Stands(hwnd, bounds), (GetWindowLongPtr(hwnd, -20).ToInt64() & 8) != 0));
            return list.Count < 200;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>
    /// The process a window belongs to. A packaged app's window belongs to a frame that the system makes for all of them; the
    /// app itself is inside it.
    /// </summary>
    public static int OwnerOf(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out int process);
        var kind = new StringBuilder(32);
        if (GetClassName(hwnd, kind, kind.Capacity) == 0 || kind.ToString() != "ApplicationFrameWindow") return process;
        var inside = FindWindowEx(hwnd, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
        return inside != IntPtr.Zero && GetWindowThreadProcessId(inside, out int own) != 0 ? own : process;
    }

    private static bool Stands(IntPtr hwnd, PixelRect bounds)
    {
        const long Tool = 0x80, NeverActive = 0x08000000;
        if ((GetWindowLongPtr(hwnd, -20).ToInt64() & (Tool | NeverActive)) != 0 || bounds.Width < 120 || bounds.Height < 80) return false;
        var kind = new StringBuilder(64);
        return GetClassName(hwnd, kind, kind.Capacity) == 0 || kind.ToString() != "#32768";   // a menu
    }

    /// <summary>What is seen of a window, without the invisible edge around it.</summary>
    public static PixelRect? Bounds(IntPtr hwnd) =>
        DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var r, Marshal.SizeOf<RECT>()) == 0 || GetWindowRect(hwnd, out r) ? new PixelRect(r.Left, r.Top, r.Width, r.Height) : null;

    private static bool Cloaked(IntPtr hwnd) => DwmGetCloaked(hwnd, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    private delegate bool WindowSeen(IntPtr hwnd, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowSeen seen, IntPtr data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string? title);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] private static extern int DwmGetCloaked(IntPtr hwnd, int what, out int value, int size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr CreateToolhelp32Snapshot(uint what, uint process);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32FirstW(IntPtr all, ref ProcessEntry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32NextW(IntPtr all, ref ProcessEntry entry);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public int Size, Uses, Id;
        public IntPtr Heap;
        public int Module, Threads, Parent, Priority, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Exe;
    }
}
