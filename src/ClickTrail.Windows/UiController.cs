using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;

namespace ClickTrail.Windows;

/// <summary>
/// Operates this computer's interface for an AI assistant the user allowed to: windows and elements through their
/// accessibility information, real mouse and keyboard input, screenshots, and opening programs. While it is in
/// control a banner says so at the top of the screen (it is kept out of screenshots and recordings); moving the
/// pointer to the top-left corner stops it for good. Typing into password fields is refused.
/// </summary>
public sealed class UiController : IUiControl, IDisposable
{
    private volatile bool _stopped;
    private ControlBanner? _banner;
    private readonly GdiScreenCaptureService _capture = new();
    private readonly WicPngEncoder _png = new();

    public bool Stopped => _stopped;

    /// <summary>Checks that the user has not taken control back, and shows the banner.</summary>
    private void Guard()
    {
        if (_stopped) throw new UiControlStoppedException();
        if (GetCursorPos(out var p) && p.X <= 2 && p.Y <= 2)
        {
            _stopped = true;
            _banner?.Close();
            throw new UiControlStoppedException();
        }
        _banner ??= new ControlBanner();
    }

    // ------------------------------------------------------------------ looking

    public IReadOnlyList<UiWindow> Windows()
    {
        if (_stopped) throw new UiControlStoppedException();
        var list = new List<UiWindow>();
        EnumWindows((hwnd, _) =>
        {
            if (list.Count >= 80 || !IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
            var title = Title(hwnd);
            if (title.Length == 0 || IsCloaked(hwnd) || (GetWindowLong(hwnd, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) != 0) return true;
            if (!GetWindowRect(hwnd, out var r) || r.Right - r.Left < 40 || r.Bottom - r.Top < 30) return true;
            list.Add(new UiWindow(title, ProgramOf(hwnd), r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public IReadOnlyList<UiElementFound> Find(string? window, string? name, string? type, int max)
    {
        if (_stopped) throw new UiControlStoppedException();
        max = Math.Clamp(max, 1, 100);
        var root = window is { Length: > 0 } ? WindowHandle(window) is { } h ? AutomationElement.FromHandle(h) : null
                                              : AutomationElement.FromHandle(GetForegroundWindow());
        if (root is null) return Array.Empty<UiElementFound>();
        var found = new List<UiElementFound>();
        var walker = TreeWalker.ControlViewWalker;
        var queue = new Queue<(AutomationElement Element, int Depth)>();
        queue.Enqueue((root, 0));
        var clock = Stopwatch.StartNew();
        int visited = 0;
        while (queue.Count > 0 && found.Count < max && visited < 5000 && clock.ElapsedMilliseconds < 5000)
        {
            var (e, depth) = queue.Dequeue();
            visited++;
            try
            {
                var c = e.Current;
                var kind = c.ControlType.ProgrammaticName.Replace("ControlType.", "").ToLowerInvariant();
                var r = c.BoundingRectangle;
                bool matches = (name is null || (c.Name ?? "").Contains(name, StringComparison.CurrentCultureIgnoreCase))
                               && (type is null || kind.Equals(type.Replace(" ", ""), StringComparison.OrdinalIgnoreCase))
                               && !c.IsOffscreen && !r.IsEmpty && r.Width > 0 && r.Height > 0;
                if (matches && depth > 0)
                    found.Add(new UiElementFound(c.Name is { Length: > 0 } n ? n : null, kind, c.AutomationId is { Length: > 0 } id ? id : null,
                        (int)r.X, (int)r.Y, (int)r.Width, (int)r.Height, c.IsEnabled));
                if (depth >= 30) continue;
                for (var child = walker.GetFirstChild(e); child is not null; child = walker.GetNextSibling(child)) queue.Enqueue((child, depth + 1));
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException) { }
        }
        return found;
    }

    public byte[] Screenshot(string? window)
    {
        Guard();
        _banner?.Hide();
        try
        {
            CaptureResult result;
            if (window is { Length: > 0 })
            {
                var h = WindowHandle(window) ?? throw new ArgumentException($"There is no window whose title contains \"{window}\".");
                GetWindowRect(h, out var r);
                result = _capture.CaptureRect(new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top));
            }
            else
            {
                GetWindowRect(GetForegroundWindow(), out var r);
                result = _capture.CaptureMonitorAt(new PixelPoint((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2));
            }
            using var frame = result.Frame ?? throw new InvalidOperationException("The screen could not be captured: " + result.FailureReason);
            using var ms = new MemoryStream();
            _png.EncodePng(frame, ms);
            return ms.ToArray();
        }
        finally
        {
            _banner?.Show();
        }
    }

    // ------------------------------------------------------------------ acting

    public bool Focus(string window)
    {
        Guard();
        if (WindowHandle(window) is not { } h) return false;
        if (IsIconic(h)) ShowWindow(h, SW_RESTORE);
        // Windows only lets the program that has the user's last input bring a window forward; a tap of Alt counts.
        keybd_event(VK_MENU_BYTE, 0, 0, UIntPtr.Zero);
        keybd_event(VK_MENU_BYTE, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        bool ok = SetForegroundWindow(h);
        Thread.Sleep(250);
        return ok;
    }

    public void Click(int x, int y, string button, bool twice)
    {
        Guard();
        if (x <= 2 && y <= 2) throw new ArgumentException("The top-left corner is where the user stops the assistant; click somewhere else.");
        Glide(x, y);
        Thread.Sleep(120); // the hand settles before it presses
        var (down, up) = Buttons(button);
        for (int i = 0; i < (twice ? 2 : 1); i++)
        {
            SendMouse(down, 0);
            Thread.Sleep(70); // a finger holds a click for a moment
            SendMouse(up, 0);
            if (twice && i == 0) Thread.Sleep(90);
        }
        Thread.Sleep(250);
    }

    public void Move(int x, int y)
    {
        Guard();
        if (x <= 2 && y <= 2) throw new ArgumentException("The top-left corner is where the user stops the assistant; move somewhere else.");
        Glide(x, y);
    }

    public void Drag(IReadOnlyList<(int X, int Y)> points, string button, bool smooth, double? seconds)
    {
        Guard();
        if (points.Count < 2) throw new ArgumentException("A drag needs at least two points.");
        if (points.Any(p => p.X <= 2 && p.Y <= 2)) throw new ArgumentException("The top-left corner is where the user stops the assistant; keep the drag away from it.");
        var stroke = new Stroke(points.Select(p => new HandPoint(p.X, p.Y, 0)).ToList(), smooth, timed: false, seconds, ScreenWidth);
        Glide(points[0].X, points[0].Y);
        Thread.Sleep(120);
        var (down, up) = Buttons(button);
        SendMouse(down, 0);
        bool released = false;
        try
        {
            Thread.Sleep(60);
            Follow(t => { var a = stroke.At(t); return (a.X, a.Y); }, stroke.Seconds, held: true);
            Place(points[^1].X, points[^1].Y);
            Thread.Sleep(80);
            SendMouse(up, 0);
            released = true;
        }
        finally
        {
            if (!released) SendMouse(up, 0); // never leave a button held down
        }
        Thread.Sleep(250);
    }

    public void Scroll(int x, int y, int notches)
    {
        Guard();
        Glide(x, y);
        Thread.Sleep(100);
        SendMouse(MOUSEEVENTF_WHEEL, Math.Clamp(notches, -50, 50) * 120);
        Thread.Sleep(200);
    }

    private static (uint Down, uint Up) Buttons(string? button) => button?.ToLowerInvariant() switch
    {
        "right" => (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP),
        "middle" => (MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP),
        _ => (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP),
    };

    // ------------------------------------------------------------------ the hand

    /// <summary>The main screen's width: it sets the pace of the hand (see <see cref="HandMotion"/>).</summary>
    private static double ScreenWidth => Math.Max(320, GetSystemMetrics(SM_CXSCREEN));

    /// <summary>Moves the pointer from where it is to (x, y) on a person's curve, at a person's pace.</summary>
    private void Glide(int x, int y)
    {
        if (GetCursorPos(out var from))
        {
            var reach = new Reach(from.X, from.Y, x, y, ScreenWidth);
            Follow(reach.At, reach.Seconds, held: false);
        }
        Place(x, y);
    }

    /// <summary>
    /// Moves the pointer along <paramref name="at"/> for <paramref name="seconds"/>, about 140 times a second, as real
    /// mouse input (so programs draw, and a recording sees the way it went). The user moving the mouse meanwhile
    /// stops the action; the top-left corner stops control altogether.
    /// </summary>
    private void Follow(Func<double, (double X, double Y)> at, double seconds, bool held)
    {
        if (seconds <= 0) return;
        timeBeginPeriod(1);
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            (int X, int Y)? sent = null;
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                if (sent is { } last && GetCursorPos(out var now))
                {
                    if (now.X <= 2 && now.Y <= 2)
                    {
                        _stopped = true;
                        _banner?.Close();
                        throw new UiControlStoppedException();
                    }
                    if (Math.Abs(now.X - last.X) > 40 || Math.Abs(now.Y - last.Y) > 40)
                        throw new InvalidOperationException("Someone moved the mouse while ClickTrail was moving it, so it stopped this action" +
                                                            (held ? " and let go of the button" : "") + ". Ask the user before trying again.");
                }
                var (px, py) = at(clock.Elapsed.TotalSeconds);
                var point = ((int)Math.Round(px), (int)Math.Round(py));
                if (point.Item1 <= 2 && point.Item2 <= 2) point = (3, 3); // never through the corner that stops control
                if (sent != point) SendMove(point.Item1, point.Item2);
                sent = point;
                Thread.Sleep(7);
            }
        }
        finally
        {
            timeEndPeriod(1);
        }
    }

    /// <summary>Puts the pointer exactly on (x, y): moved there as mouse input, then set to the very pixel.</summary>
    private static void Place(int x, int y)
    {
        SendMove(x, y);
        if (!GetCursorPos(out var p) || p.X != x || p.Y != y) SetCursorPos(x, y);
    }

    /// <summary>An absolute mouse move over the whole desktop (all screens), as the mouse itself would send it.</summary>
    private static void SendMove(int x, int y)
    {
        int vx = GetSystemMetrics(SM_XVIRTUALSCREEN), vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vw = Math.Max(2, GetSystemMetrics(SM_CXVIRTUALSCREEN)), vh = Math.Max(2, GetSystemMetrics(SM_CYVIRTUALSCREEN));
        var input = new INPUT
        {
            type = INPUT_MOUSE,
            u = new InputUnion
            {
                mi = new MOUSEINPUT
                {
                    dx = (int)Math.Round((x - vx) * 65535.0 / (vw - 1)),
                    dy = (int)Math.Round((y - vy) * 65535.0 / (vh - 1)),
                    dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
                },
            },
        };
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    public void Type(string text)
    {
        Guard();
        try
        {
            if (AutomationElement.FocusedElement?.Current.IsPassword == true)
                throw new InvalidOperationException("The focused field is a password field. Passwords are never typed by the assistant: ask the user to type it.");
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException) { }
        foreach (var ch in text.Replace("\r\n", "\n"))
        {
            if (_stopped) throw new UiControlStoppedException();
            if (ch == '\n') Press(new List<ushort>(), VK_RETURN);
            else if (ch == '\t') Press(new List<ushort>(), VK_TAB);
            else
            {
                SendKey(0, ch, KEYEVENTF_UNICODE);
                SendKey(0, ch, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP);
            }
            Thread.Sleep(8);
        }
        Thread.Sleep(150);
    }

    public void Keys(string keys)
    {
        Guard();
        var modifiers = new List<ushort>();
        ushort? key = null;
        foreach (var raw in keys.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl" or "control": modifiers.Add(VK_CONTROL); break;
                case "alt": modifiers.Add(VK_MENU); break;
                case "shift": modifiers.Add(VK_SHIFT); break;
                case "win" or "windows" or "meta": modifiers.Add(VK_LWIN); break;
                default:
                    if (key is not null) throw new ArgumentException($"\"{keys}\" names two keys; press them one after the other.");
                    key = KeyCode(raw) ?? throw new ArgumentException($"\"{raw}\" is not a key ClickTrail knows (try Enter, Tab, Escape, Up, F5, A, 1).");
                    break;
            }
        }
        if (key is null && modifiers.Count == 0) throw new ArgumentException("Name a key, such as Enter or Ctrl+S.");
        if (key is { } k) Press(modifiers, k);
        else
        {
            foreach (var m in modifiers) SendKey(m, '\0', 0);
            foreach (var m in Enumerable.Reverse(modifiers)) SendKey(m, '\0', KEYEVENTF_KEYUP);
        }
        Thread.Sleep(250);
    }

    public void Launch(string target, string? arguments)
    {
        Guard();
        if (string.IsNullOrWhiteSpace(target)) throw new ArgumentException("Name a program, document or web address to open.");
        Process.Start(new ProcessStartInfo(target, arguments ?? "") { UseShellExecute = true })?.Dispose();
        Thread.Sleep(1200);
    }

    private static ushort? KeyCode(string raw)
    {
        var name = raw.ToLowerInvariant() switch
        {
            "esc" => "Escape",
            "return" => "Enter",
            "del" => "Delete",
            "ins" => "Insert",
            "pgup" => "PageUp",
            "pgdn" => "PageDown",
            "bksp" => "Backspace",
            "arrowup" => "Up",
            "arrowdown" => "Down",
            "arrowleft" => "Left",
            "arrowright" => "Right",
            "spacebar" => "Space",
            _ => raw,
        };
        return DesktopIntegration.VirtualKey(name.Length == 1 ? name.ToUpperInvariant() : name) is { } vk ? (ushort)vk : null;
    }

    private static void Press(List<ushort> modifiers, ushort key)
    {
        foreach (var m in modifiers) SendKey(m, '\0', 0);
        SendKey(key, '\0', Extended(key) ? KEYEVENTF_EXTENDEDKEY : 0);
        SendKey(key, '\0', (Extended(key) ? KEYEVENTF_EXTENDEDKEY : 0) | KEYEVENTF_KEYUP);
        foreach (var m in Enumerable.Reverse(modifiers)) SendKey(m, '\0', KEYEVENTF_KEYUP);
    }

    private static bool Extended(ushort vk) => vk is 0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28 or 0x2D or 0x2E;

    // ------------------------------------------------------------------ windows by title

    private static IntPtr? WindowHandle(string titlePart)
    {
        IntPtr? found = null;
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || IsCloaked(hwnd)) return true;
            if (Title(hwnd).Contains(titlePart, StringComparison.CurrentCultureIgnoreCase)) { found = hwnd; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static string Title(IntPtr hwnd)
    {
        int length = GetWindowTextLength(hwnd);
        if (length == 0) return "";
        var sb = new StringBuilder(length + 1);
        GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private static string? ProgramOf(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        try { using var p = Process.GetProcessById((int)pid); return p.ProcessName; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return null; }
    }

    private static bool IsCloaked(IntPtr hwnd) => DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, 4) == 0 && cloaked != 0;

    public void Dispose() => _banner?.Close();

    // ------------------------------------------------------------------ the banner

    /// <summary>"An AI assistant is operating this computer" along the top of the screen; click-through and kept out of captures.</summary>
    private sealed class ControlBanner
    {
        private readonly Dispatcher _dispatcher;
        private Window? _window;

        public ControlBanner()
        {
            Dispatcher? dispatcher = null;
            using var ready = new ManualResetEventSlim();
            var thread = new Thread(() =>
            {
                dispatcher = Dispatcher.CurrentDispatcher;
                ready.Set();
                Dispatcher.Run();
            }) { IsBackground = true, Name = "ClickTrail control banner" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.Wait();
            _dispatcher = dispatcher!;
            _dispatcher.Invoke(Create);
        }

        private void Create()
        {
            var text = new TextBlock
            {
                Text = "An AI assistant is operating this computer  ·  move the pointer to the top-left corner to stop it",
                Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(16, 6, 16, 7),
            };
            _window = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true,
                ShowInTaskbar = false, ShowActivated = false, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight,
                Content = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(0xE6, 0xB4, 0x23, 0x18)), CornerRadius = new CornerRadius(0, 0, 10, 10), Child = text,
                },
            };
            _window.SourceInitialized += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(_window).Handle;
                OverlayInterop.MakeClickThrough(hwnd);
                OverlayInterop.ExcludeFromCapture(hwnd);
            };
            _window.Loaded += (_, _) =>
            {
                _window.Left = SystemParameters.WorkArea.Left + (SystemParameters.WorkArea.Width - _window.ActualWidth) / 2;
                _window.Top = SystemParameters.WorkArea.Top;
            };
            _window.Show();
        }

        public void Hide() => _dispatcher.Invoke(() => _window?.Hide());
        public void Show() => _dispatcher.Invoke(() => _window?.Show());
        public void Close() => _dispatcher.BeginInvoke(() => { _window?.Close(); _dispatcher.InvokeShutdown(); });
    }

    // ------------------------------------------------------------------ input

    private static void SendMouse(uint flags, int data)
    {
        var input = new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = flags, mouseData = data } } };
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    private static void SendKey(ushort vk, char unicode, uint flags)
    {
        var input = new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = unicode, dwFlags = flags } } };
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    private const int INPUT_MOUSE = 0, INPUT_KEYBOARD = 1, GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, SW_RESTORE = 9, DWMWA_CLOAKED = 14;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x02, MOUSEEVENTF_LEFTUP = 0x04, MOUSEEVENTF_RIGHTDOWN = 0x08, MOUSEEVENTF_RIGHTUP = 0x10,
        MOUSEEVENTF_MIDDLEDOWN = 0x20, MOUSEEVENTF_MIDDLEUP = 0x40, MOUSEEVENTF_WHEEL = 0x800,
        MOUSEEVENTF_MOVE = 0x1, MOUSEEVENTF_ABSOLUTE = 0x8000, MOUSEEVENTF_VIRTUALDESK = 0x4000;
    private const int SM_CXSCREEN = 0, SM_XVIRTUALSCREEN = 76, SM_YVIRTUALSCREEN = 77, SM_CXVIRTUALSCREEN = 78, SM_CYVIRTUALSCREEN = 79;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x1, KEYEVENTF_KEYUP = 0x2, KEYEVENTF_UNICODE = 0x4;
    private const ushort VK_RETURN = 0x0D, VK_TAB = 0x09, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B;
    private const byte VK_MENU_BYTE = 0x12;

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int dx, dy; public int mouseData; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort wVk; public char wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] private struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public int type; public InputUnion u; }
    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint period);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
}
