using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClickTrail.Windows;

/// <summary>What a global shortcut asks for.</summary>
public enum HotkeyAction { StartOrResume = 1, Pause, Stop, Comment, CaptureNow }

/// <summary>A global shortcut: modifier flags (MOD_ALT=1, MOD_CONTROL=2, MOD_SHIFT=4) and a virtual key.</summary>
public sealed record GlobalHotkey(HotkeyAction Action, uint Modifiers, uint Key, string Text);

/// <summary>
/// Everything that needs a native window but no visible one: global shortcuts, the notification-area (tray) icon
/// and lock / unlock notifications. Runs on the UI thread through a hidden message-only window.
/// </summary>
public sealed class DesktopIntegration : IDisposable
{
    public static IReadOnlyList<GlobalHotkey> DefaultHotkeys { get; } = new[]
    {
        new GlobalHotkey(HotkeyAction.StartOrResume, MOD_CONTROL | MOD_ALT, 0x78, "Ctrl+Alt+F9"),
        new GlobalHotkey(HotkeyAction.Pause, MOD_CONTROL | MOD_ALT, 0x79, "Ctrl+Alt+F10"),
        new GlobalHotkey(HotkeyAction.Stop, MOD_CONTROL | MOD_ALT, 0x7A, "Ctrl+Alt+F11"),
        new GlobalHotkey(HotkeyAction.Comment, MOD_CONTROL | MOD_ALT, 0x7B, "Ctrl+Alt+F12"),
        new GlobalHotkey(HotkeyAction.CaptureNow, MOD_CONTROL | MOD_ALT, 0x77, "Ctrl+Alt+F8"),
    };

    private const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;

    /// <summary>The shortcuts chosen in Settings (combinations that cannot be mapped to a key are left out).</summary>
    public static IReadOnlyList<GlobalHotkey> FromSettings(ClickTrail.Core.Settings.GlobalShortcuts s)
    {
        var list = new List<GlobalHotkey>();
        void Add(HotkeyAction action, string text)
        {
            if (ClickTrail.Core.Settings.KeyCombo.Parse(text) is not { } c || VirtualKey(c.Key) is not { } vk) return;
            uint mods = (c.Ctrl ? MOD_CONTROL : 0) | (c.Alt ? MOD_ALT : 0) | (c.Shift ? MOD_SHIFT : 0) | (c.Win ? MOD_WIN : 0);
            list.Add(new GlobalHotkey(action, mods, vk, c.ToString()));
        }
        Add(HotkeyAction.StartOrResume, s.StartOrResume);
        Add(HotkeyAction.Pause, s.Pause);
        Add(HotkeyAction.Stop, s.Stop);
        Add(HotkeyAction.Comment, s.Comment);
        Add(HotkeyAction.CaptureNow, s.CaptureNow);
        return list;
    }

    /// <summary>The virtual-key code for a key name from <see cref="ClickTrail.Core.Settings.KeyCombo"/>.</summary>
    internal static uint? VirtualKey(string key)
    {
        var name = key switch
        {
            "Backspace" => "Back",
            "ScrollLock" => "Scroll",
            _ when key.Length == 1 && char.IsDigit(key[0]) => "D" + key,
            _ => key,
        };
        if (!Enum.TryParse<System.Windows.Input.Key>(name, ignoreCase: true, out var k)) return null;
        int vk = System.Windows.Input.KeyInterop.VirtualKeyFromKey(k);
        return vk == 0 ? null : (uint)vk;
    }
    private const int WM_HOTKEY = 0x0312, WM_WTSSESSION_CHANGE = 0x02B1, WM_APP_TRAY = 0x8000 + 77;
    private const int WTS_SESSION_LOCK = 7, WTS_SESSION_UNLOCK = 8;
    private const int WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205, WM_CONTEXTMENU = 0x007B, NIN_SELECT = 0x0400;

    private readonly HwndSource _window;
    private readonly HashSet<int> _registered = new();
    private readonly List<string> _failed = new();
    private IntPtr _icon;
    private bool _trayAdded;
    private (string Tip, Color Dot)? _lastTray;
    private bool _sessionRegistered;

    public DesktopIntegration()
    {
        // A hidden tool window (never shown, never in the taskbar). Not message-only: those miss the broadcast that
        // tells programs the taskbar was restarted, after which the tray icon has to be added again.
        var p = new HwndSourceParameters("ClickTrail integration")
        {
            Width = 0, Height = 0, PositionX = -32000, PositionY = -32000,
            WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x00000080 | 0x08000000, // WS_POPUP; WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
        };
        _window = new HwndSource(p);
        _window.AddHook(WndProc);
        _sessionRegistered = WTSRegisterSessionNotification(_window.Handle, 0);
        TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
    }

    private uint TaskbarCreated { get; }

    public event EventHandler<HotkeyAction>? HotkeyPressed;
    public event EventHandler? Locked;
    public event EventHandler? Unlocked;
    public event EventHandler? TrayClicked;
    public event EventHandler? TrayMenuRequested;

    /// <summary>Shortcuts another program already uses (they stay unavailable until it releases them).</summary>
    public IReadOnlyList<string> FailedHotkeys => _failed;

    public void RegisterHotkeys(IEnumerable<GlobalHotkey> hotkeys)
    {
        UnregisterHotkeys();
        foreach (var h in hotkeys)
        {
            if (RegisterHotKey(_window.Handle, (int)h.Action, h.Modifiers | MOD_NOREPEAT, h.Key)) _registered.Add((int)h.Action);
            else _failed.Add(h.Text);
        }
    }

    public void UnregisterHotkeys()
    {
        foreach (var id in _registered) UnregisterHotKey(_window.Handle, id);
        _registered.Clear();
        _failed.Clear();
    }

    /// <summary>Shows or updates the tray icon: a coloured dot (red while recording, amber when paused).</summary>
    public void ShowTray(string tooltip, Color dot)
    {
        _lastTray = (tooltip, dot);
        var icon = CreateDotIcon(dot);
        var data = NewData();
        data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP;
        data.uCallbackMessage = WM_APP_TRAY;
        data.hIcon = icon;
        data.szTip = tooltip.Length > 127 ? tooltip[..127] : tooltip;
        bool ok = _trayAdded ? Shell_NotifyIcon(NIM_MODIFY, ref data) : Shell_NotifyIcon(NIM_ADD, ref data);
        if (ok && !_trayAdded)
        {
            _trayAdded = true;
            data.uVersion = 4; // NOTIFYICON_VERSION_4
            Shell_NotifyIcon(NIM_SETVERSION, ref data);
        }
        if (_icon != IntPtr.Zero) DestroyIcon(_icon);
        _icon = icon;
    }

    public void HideTray()
    {
        if (!_trayAdded) return;
        var data = NewData();
        Shell_NotifyIcon(NIM_DELETE, ref data);
        _trayAdded = false;
        _lastTray = null;
    }

    public bool IsTrayVisible => _trayAdded;

    private NOTIFYICONDATA NewData() => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _window.Handle,
        uID = 1,
        szTip = "",
        szInfo = "",
        szInfoTitle = "",
    };

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_HOTKEY when Enum.IsDefined(typeof(HotkeyAction), wParam.ToInt32()):
                HotkeyPressed?.Invoke(this, (HotkeyAction)wParam.ToInt32());
                handled = true;
                break;
            case WM_WTSSESSION_CHANGE:
                if (wParam.ToInt32() == WTS_SESSION_LOCK) Locked?.Invoke(this, EventArgs.Empty);
                else if (wParam.ToInt32() == WTS_SESSION_UNLOCK) Unlocked?.Invoke(this, EventArgs.Empty);
                break;
            case WM_APP_TRAY:
                int evt = lParam.ToInt32() & 0xFFFF;
                if (evt is WM_LBUTTONUP or NIN_SELECT) TrayClicked?.Invoke(this, EventArgs.Empty);
                else if (evt is WM_RBUTTONUP or WM_CONTEXTMENU) TrayMenuRequested?.Invoke(this, EventArgs.Empty);
                handled = true;
                break;
            default:
                // Explorer restarted: the tray is empty again, so add the icon back.
                if (TaskbarCreated != 0 && msg == (int)TaskbarCreated && _lastTray is { } t)
                {
                    _trayAdded = false;
                    ShowTray(t.Tip, t.Dot);
                }
                break;
        }
        return IntPtr.Zero;
    }

    /// <summary>A 32×32 icon: a filled dot with a white ring, drawn with WPF and turned into an HICON.</summary>
    internal static IntPtr CreateDotIcon(Color color)
    {
        const int size = 32;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawEllipse(new SolidColorBrush(color), new Pen(Brushes.White, 3), new System.Windows.Point(16, 16), 12, 12);
        }
        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        var px = new byte[size * size * 4];
        rtb.CopyPixels(px, size * 4, 0);
        // Icons are bottom-up DIBs only through BITMAPINFO; CreateBitmap takes top-down rows.
        IntPtr color32 = CreateBitmap(size, size, 1, 32, px);
        IntPtr mask = CreateBitmap(size, size, 1, 1, new byte[size * size / 8]);
        try
        {
            var info = new ICONINFO { fIcon = true, hbmColor = color32, hbmMask = mask };
            return CreateIconIndirect(ref info);
        }
        finally
        {
            DeleteObject(color32);
            DeleteObject(mask);
        }
    }

    public void Dispose()
    {
        UnregisterHotkeys();
        HideTray();
        if (_sessionRegistered) WTSUnRegisterSessionNotification(_window.Handle);
        if (_icon != IntPtr.Zero) DestroyIcon(_icon);
        _icon = IntPtr.Zero;
        _window.RemoveHook(WndProc);
        _window.Dispose();
    }

    // ------------------------------------------------------------------ native

    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    private const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_SHOWTIP = 0x80;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        [MarshalAs(UnmanagedType.Bool)] public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATA data);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("wtsapi32.dll")]
    private static extern bool WTSRegisterSessionNotification(IntPtr hwnd, int flags);
    [DllImport("wtsapi32.dll")]
    private static extern bool WTSUnRegisterSessionNotification(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")]
    private static extern IntPtr CreateIconIndirect(ref ICONINFO info);
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateBitmap(int width, int height, uint planes, uint bitsPerPixel, byte[] bits);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);
}
