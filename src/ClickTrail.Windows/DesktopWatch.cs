using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using static ClickTrail.Windows.Interop.NativeMethods;

namespace ClickTrail.Windows;

/// <summary>What the screen shows.</summary>
public enum ScreenShows
{
    /// <summary>The user's programs, as usual.</summary>
    Programs,
    /// <summary>The system asks for permission to make changes.</summary>
    Prompt,
    /// <summary>Something else that no program can see or record: the lock screen, a screen saver, a protected password entry.</summary>
    Other,
}

/// <summary>
/// Tells when the screen no longer shows the user's programs, and when it does again. The system says so itself; a look
/// twice a second makes sure that no change is missed. Belongs to the UI thread.
/// </summary>
public sealed class DesktopWatch : IDisposable
{
    private const uint EVENT_SYSTEM_DESKTOPSWITCH = 0x0020, WINEVENT_OUTOFCONTEXT = 0;
    private const int UOI_NAME = 2;
    /// <summary>The program that shows the system's permission prompts.</summary>
    private const string PromptProgram = "consent";

    private readonly Func<ScreenShows> _look;
    private readonly DispatcherTimer _timer;
    private readonly WinEventProc _switched;   // kept here: the system calls it for as long as it is registered
    private IntPtr _hook;
    private ScreenShows _last;

    public DesktopWatch() : this(Now, TimeSpan.FromMilliseconds(500)) { }

    internal DesktopWatch(Func<ScreenShows> look, TimeSpan every)
    {
        _look = look;
        _timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = every };
        _timer.Tick += (_, _) => Look();
        _switched = (_, _, _, _, _, _, _) => Look();
    }

    public event EventHandler<ScreenShows>? Changed;

    /// <summary>Whether it is watching. What the screen shows when this is turned on is not told as a change.</summary>
    public bool IsOn
    {
        get => _timer.IsEnabled;
        set
        {
            if (value == _timer.IsEnabled) return;
            if (value)
            {
                _last = _look();
                _hook = SetWinEventHook(EVENT_SYSTEM_DESKTOPSWITCH, EVENT_SYSTEM_DESKTOPSWITCH, IntPtr.Zero, _switched, 0, 0, WINEVENT_OUTOFCONTEXT);
                _timer.Start();
            }
            else
            {
                _timer.Stop();
                if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
                _hook = IntPtr.Zero;
            }
        }
    }

    internal void Look()
    {
        var now = _look();
        if (now == _last || !IsOn) return;
        // A prompt that is just closing may be seen without its program: it stays the prompt until the programs are back.
        if (_last == ScreenShows.Prompt && now == ScreenShows.Other) return;
        _last = now;
        Changed?.Invoke(this, now);
    }

    /// <summary>What the screen shows at this moment.</summary>
    public static ScreenShows Now()
    {
        if (IsOurDesktop()) return PromptInFront() ? ScreenShows.Prompt : ScreenShows.Programs;
        return IsRunning(PromptProgram) ? ScreenShows.Prompt : ScreenShows.Other;
    }

    /// <summary>Whether what is typed and clicked goes to the desktop that this program is on.</summary>
    private static bool IsOurDesktop()
    {
        var shown = OpenInputDesktop(0, false, 0x0001);   // DESKTOP_READOBJECTS; refused for the system's own desktop
        if (shown == IntPtr.Zero) return false;
        try { return NameOf(shown) is not { } name || NameOf(GetThreadDesktop(GetCurrentThreadId())) is not { } ours || name == ours; }
        finally { CloseDesktop(shown); }
    }

    private static string? NameOf(IntPtr desktop)
    {
        var name = new char[128];
        return GetUserObjectInformation(desktop, UOI_NAME, name, name.Length * sizeof(char), out int bytes) && bytes >= 2
            ? new string(name, 0, Math.Min(name.Length, bytes / sizeof(char))).TrimEnd('\0') : null;
    }

    private static int _front;
    private static bool _frontIsPrompt;

    /// <summary>A prompt can also be shown among the other windows; then it is the window in front.</summary>
    private static bool PromptInFront()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out int process) == 0) return false;
        if (process == _front) return _frontIsPrompt;
        _front = process;
        try
        {
            using var program = Process.GetProcessById(process);
            _frontIsPrompt = program.ProcessName.Equals(PromptProgram, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception) { _frontIsPrompt = false; }
        return _frontIsPrompt;
    }

    private static bool IsRunning(string program)
    {
        try
        {
            var found = Process.GetProcessesByName(program);
            foreach (var p in found) p.Dispose();
            return found.Length > 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { return false; }
    }

    public void Dispose() => IsOn = false;

    private delegate void WinEventProc(IntPtr hook, uint what, IntPtr window, int item, int child, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEventProc proc, uint process, uint thread, uint flags);
    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")]
    private static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetUserObjectInformationW")]
    private static extern bool GetUserObjectInformation(IntPtr handle, int what, [Out] char[] text, int bytes, out int needed);
}
