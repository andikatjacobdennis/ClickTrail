using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using ClickTrail.Core.Input;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using static ClickTrail.Windows.Interop.NativeMethods;

namespace ClickTrail.Windows;

/// <summary>
/// Window and process identification. Uses InternalGetWindowText, which reads the caption without sending
/// messages, so a hung target application cannot block the recorder.
/// </summary>
public sealed class Win32WindowInfoService : IWindowInfoService
{
    private readonly int _ownProcessId = Environment.ProcessId;
    private readonly ConcurrentDictionary<int, (string? Exe, string? Description, string? Version, long Expires)> _processCache = new();

    public WindowTarget? TargetAt(PixelPoint point)
    {
        var hwnd = WindowFromPoint(new POINT { X = point.X, Y = point.Y });
        return Describe(hwnd == IntPtr.Zero ? IntPtr.Zero : GetAncestor(hwnd, GA_ROOT));
    }

    public WindowTarget? ForegroundTarget() => Describe(GetForegroundWindow());

    private WindowTarget? Describe(IntPtr root)
    {
        if (root == IntPtr.Zero) return null;
        GetWindowThreadProcessId(root, out int pid);
        PixelRect? bounds = null;
        if (DwmGetWindowAttribute(root, DWMWA_EXTENDED_FRAME_BOUNDS, out var r, System.Runtime.InteropServices.Marshal.SizeOf<RECT>()) == 0
            || GetWindowRect(root, out r))
        {
            bounds = new PixelRect(r.Left, r.Top, r.Width, r.Height);
        }
        return new WindowTarget(root.ToInt64(), pid, pid == _ownProcessId, bounds);
    }

    public WindowContext Describe(WindowTarget target)
    {
        var hwnd = new IntPtr(target.Handle);
        string? title = null, cls = null;
        if (IsWindow(hwnd))
        {
            var sb = new StringBuilder(512);
            if (InternalGetWindowText(hwnd, sb, sb.Capacity) > 0) title = sb.ToString();
            sb.Clear();
            if (GetClassName(hwnd, sb, 256) > 0) cls = sb.ToString();
        }

        var (exe, description, version) = ProcessInfo(target.ProcessId);
        string? app = description;
        switch (cls)
        {
            case "Shell_TrayWnd":
            case "Shell_SecondaryTrayWnd":
                title ??= "Taskbar";
                app = "Taskbar";
                break;
            case "Progman":
            case "WorkerW":
                title ??= "Desktop";
                app = "Desktop";
                break;
            case "ApplicationFrameWindow":
                // Packaged apps are hosted by ApplicationFrameHost; the window title names the app.
                app = title ?? app;
                break;
        }
        return new WindowContext(title, exe, app, version);
    }

    private (string? Exe, string? Description, string? Version) ProcessInfo(int pid)
    {
        long now = Environment.TickCount64;
        if (_processCache.TryGetValue(pid, out var cached) && cached.Expires > now)
            return (cached.Exe, cached.Description, cached.Version);

        string? exe = null, description = null, version = null;
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle != IntPtr.Zero)
        {
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                if (QueryFullProcessImageName(handle, 0, sb, ref size))
                {
                    var path = sb.ToString();
                    exe = Path.GetFileName(path);
                    try
                    {
                        var info = FileVersionInfo.GetVersionInfo(path);
                        description = string.IsNullOrWhiteSpace(info.FileDescription) ? null : info.FileDescription.Trim();
                        var v = string.IsNullOrWhiteSpace(info.ProductVersion) ? info.FileVersion : info.ProductVersion;
                        version = string.IsNullOrWhiteSpace(v) ? null : v.Trim();
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                    {
                        description = null;
                    }
                }
            }
            finally
            {
                CloseHandle(handle);
            }
        }
        description ??= exe is null ? null : Path.GetFileNameWithoutExtension(exe);
        _processCache[pid] = (exe, description, version, now + 30_000);
        return (exe, description, version);
    }

    /// <summary>Visible, not minimised, not hidden-by-the-system top-level windows, front to back.</summary>
    public IReadOnlyList<VisibleWindow> VisibleWindows()
    {
        var result = new List<VisibleWindow>();
        EnumWindows((hwnd, _) =>
        {
            if (result.Count >= 400) return false;
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
            if (DwmGetCloaked(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            if (Describe(hwnd) is not { Bounds: { IsEmpty: false } b } target || target.IsRecorderOwned) return true;
            result.Add(new VisibleWindow(b, ProcessInfo(target.ProcessId).Exe));
            return true;
        }, IntPtr.Zero);
        return result;
    }

    private const int DWMWA_CLOAKED = 14;
    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr data);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr data);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int DwmGetCloaked(IntPtr hwnd, int attr, out int value, int size);

    private static readonly int[] ModifierKeys = { 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C };

    public IReadOnlyCollection<int> GetHeldModifierKeys() =>
        ModifierKeys.Where(vk => (GetAsyncKeyState(vk) & 0x8000) != 0).ToArray();

    public GroupingOptions GetGroupingOptions(long ticksPerMillisecond) => new()
    {
        TicksPerMillisecond = ticksPerMillisecond,
        DoubleClickTimeMs = (int)Math.Clamp(GetDoubleClickTime(), 100u, 5000u),
        DoubleClickWidth = Math.Max(1, GetSystemMetrics(SM_CXDOUBLECLK)),
        DoubleClickHeight = Math.Max(1, GetSystemMetrics(SM_CYDOUBLECLK)),
        DragWidth = Math.Max(1, GetSystemMetrics(SM_CXDRAG)),
        DragHeight = Math.Max(1, GetSystemMetrics(SM_CYDRAG)),
    };
}
