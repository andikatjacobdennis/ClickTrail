using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using ClickTrail.Core.Input;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using static ClickTrail.Windows.Interop.NativeMethods;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Windows;

/// <summary>
/// Global input observation through WH_MOUSE_LL / WH_KEYBOARD_LL hooks on a dedicated message-loop thread.
/// The callbacks only copy a few integers into a bounded channel and return; all processing happens elsewhere.
/// Keyboard events carry virtual-key codes only (no characters, no scan-code translation), and the grouper
/// discards everything that is typing.
/// </summary>
public sealed class LowLevelInputObservationService : IInputObservationService
{
    /// <summary>
    /// Detects hooks that Windows removed silently. Windows unhooks a low-level hook whose callback takes longer than
    /// its LowLevelHooksTimeout (likely when the machine is overloaded or paging); input then simply stops arriving.
    /// The hooks are considered lost when the session saw input (GetLastInputInfo, which counts every mouse move) more
    /// than <paramref name="graceMs"/> ago that none of our callbacks saw. Tick values wrap around after 49.7 days,
    /// so all comparisons use unsigned differences.
    /// </summary>
    internal static bool HooksLost(uint lastInputTick, uint lastCallbackTick, uint nowTick, uint graceMs = 1500)
    {
        int inputAfterCallback = unchecked((int)(lastInputTick - lastCallbackTick));
        uint sinceInput = unchecked(nowTick - lastInputTick);
        return inputAfterCallback > 250 && sinceInput >= graceMs && sinceInput < 60_000;
    }

    public IInputObservationRun Start() => HookRun.Start();

    internal sealed class HookRun : IInputObservationRun
    {
        public const int QueueCapacity = 4096;
        /// <summary>After this many failed reinstall attempts in a row the run reports a failure (recording stops safely).</summary>
        public const int MaxReinstallFailures = 5;

        private readonly Channel<RawInputEvent> _channel = Channel.CreateBounded<RawInputEvent>(
            new BoundedChannelOptions(QueueCapacity) { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });
        private readonly HookProc _mouseProc;
        private readonly HookProc _keyboardProc;
        private readonly ManualResetEventSlim _ready = new();
        private Thread? _thread;
        private uint _threadId;
        private IntPtr _mouseHook, _keyboardHook;
        private int _installError;
        private int _dropped;
        private long _nextId;
        private int _stopped;
        private uint _lastCallbackTick;
        private int _reinstalls;
        private int _reinstallFailures;
        private uint _lastReinstallTick;
        /// <summary>The mouse buttons held down now (one bit each), as the hook saw them.</summary>
        private int _held;
        private long _lastMove;
        /// <summary>Moves are reported only with a button held, and at most this often (8 ms: 125 a second).</summary>
        private static readonly long MoveInterval = Stopwatch.Frequency / 125;

        private HookRun()
        {
            _mouseProc = MouseProc;
            _keyboardProc = KeyboardProc;
        }

        public ChannelReader<RawInputEvent> Events => _channel.Reader;
        public int DroppedEvents => Volatile.Read(ref _dropped);
        internal bool HooksInstalled => _mouseHook != IntPtr.Zero && _keyboardHook != IntPtr.Zero;
        /// <summary>How often the watchdog had to reinstall hooks that Windows removed.</summary>
        public int HookReinstalls => Volatile.Read(ref _reinstalls);

        public static HookRun Start()
        {
            var run = new HookRun();
            // High priority: the callbacks must return within Windows' hook timeout even when the machine is busy.
            run._thread = new Thread(run.ThreadMain) { IsBackground = true, Name = "ClickTrail input hooks", Priority = ThreadPriority.Highest };
            run._thread.Start();
            if (!run._ready.Wait(TimeSpan.FromSeconds(5)))
            {
                run.Stop();
                throw new InvalidOperationException(T("Input observation did not start in time."));
            }
            if (!run.HooksInstalled)
            {
                int err = run._installError;
                run.Stop();
                throw new InvalidOperationException(T($"Global input hooks could not be installed (system error {err})."));
            }
            return run;
        }

        private void ThreadMain()
        {
            _threadId = GetCurrentThreadId();
            // Make sure the thread has a message queue before anybody posts WM_QUIT to it.
            PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
            var module = GetModuleHandle(null);
            _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, module, 0);
            if (_mouseHook == IntPtr.Zero) _installError = Marshal.GetLastWin32Error();
            _keyboardHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardProc, module, 0);
            if (_keyboardHook == IntPtr.Zero) _installError = Marshal.GetLastWin32Error();
            _lastCallbackTick = (uint)Environment.TickCount;
            _ready.Set();
            var timer = UIntPtr.Zero;
            try
            {
                if (HooksInstalled)
                {
                    timer = SetTimer(IntPtr.Zero, UIntPtr.Zero, 1000, IntPtr.Zero); // watchdog, see HooksLost
                    while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
                    {
                        if (msg.message == WM_TIMER) CheckHooks(module);
                    }
                }
            }
            catch (Exception ex)
            {
                // Never let the hook thread die silently: the observer sees the failure and recording stops safely.
                _channel.Writer.TryComplete(ex);
            }
            finally
            {
                if (timer != UIntPtr.Zero) KillTimer(IntPtr.Zero, timer);
                if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
                if (_keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(_keyboardHook);
                _mouseHook = _keyboardHook = IntPtr.Zero;
                _channel.Writer.TryComplete();
            }
        }

        /// <summary>Runs on the hook thread once a second: reinstalls hooks Windows removed silently.</summary>
        private void CheckHooks(IntPtr module)
        {
            if (Volatile.Read(ref _stopped) != 0) return;
            var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
            if (!GetLastInputInfo(ref info)) return;
            uint now = (uint)Environment.TickCount;
            if (!HooksLost(info.dwTime, Volatile.Read(ref _lastCallbackTick), now)) return;
            if (_lastReinstallTick != 0 && unchecked(now - _lastReinstallTick) < 5000) return; // at most every 5 s

            _lastReinstallTick = now;
            if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
            if (_keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(_keyboardHook);
            _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, module, 0);
            _keyboardHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardProc, module, 0);
            _lastCallbackTick = now;
            if (HooksInstalled)
            {
                Interlocked.Increment(ref _reinstalls);
                _reinstallFailures = 0;
                // Input was missed: skip an event id so the observer resynchronises button and key state.
                Interlocked.Increment(ref _nextId);
            }
            else if (++_reinstallFailures >= MaxReinstallFailures)
            {
                _channel.Writer.TryComplete(new InvalidOperationException(
                    T($"Windows removed the input hooks and they could not be reinstalled (system error {Marshal.GetLastWin32Error()}).")));
            }
        }

        private void Write(in RawInputEvent e)
        {
            if (!_channel.Writer.TryWrite(e)) Interlocked.Increment(ref _dropped);
        }

        private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            _lastCallbackTick = (uint)Environment.TickCount; // every call, including moves: proves the hook is alive
            if (nCode >= 0 && Volatile.Read(ref _stopped) == 0)
            {
                int msg = (int)wParam;
                RawInputKind? kind = null;
                MouseButton button = MouseButton.None;
                switch (msg)
                {
                    case WM_LBUTTONDOWN: kind = RawInputKind.MouseDown; button = MouseButton.Left; break;
                    case WM_LBUTTONUP: kind = RawInputKind.MouseUp; button = MouseButton.Left; break;
                    case WM_RBUTTONDOWN: kind = RawInputKind.MouseDown; button = MouseButton.Right; break;
                    case WM_RBUTTONUP: kind = RawInputKind.MouseUp; button = MouseButton.Right; break;
                    case WM_MBUTTONDOWN: kind = RawInputKind.MouseDown; button = MouseButton.Middle; break;
                    case WM_MBUTTONUP: kind = RawInputKind.MouseUp; button = MouseButton.Middle; break;
                    case WM_MOUSEWHEEL: kind = RawInputKind.MouseWheel; break;
                    case WM_MOUSEMOVE when _held != 0:
                        // The way a drag goes: a few integers, at most every 8 ms, and only while a button is held.
                        long now = Stopwatch.GetTimestamp();
                        if (now - _lastMove >= MoveInterval) { kind = RawInputKind.MouseMove; _lastMove = now; }
                        break;
                }
                // Which buttons are held decides whether moves are reported.
                switch (msg)
                {
                    case WM_LBUTTONDOWN: _held |= 1; break;
                    case WM_LBUTTONUP: _held &= ~1; break;
                    case WM_RBUTTONDOWN: _held |= 2; break;
                    case WM_RBUTTONUP: _held &= ~2; break;
                    case WM_MBUTTONDOWN: _held |= 4; break;
                    case WM_MBUTTONUP: _held &= ~4; break;
                }
                if (kind is { } k)
                {
                    // MSLLHOOKSTRUCT: pt.x (0), pt.y (4), mouseData (8). Read directly: no marshalling, no allocation.
                    int x = Marshal.ReadInt32(lParam, 0), y = Marshal.ReadInt32(lParam, 4);
                    int mouseData = Marshal.ReadInt32(lParam, 8);
                    int delta = k == RawInputKind.MouseWheel ? (short)(mouseData >> 16) : 0;
                    Write(new RawInputEvent(Interlocked.Increment(ref _nextId), k, Stopwatch.GetTimestamp(), button,
                        new PixelPoint(x, y), delta));
                }
            }
            return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        }

        private IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            _lastCallbackTick = (uint)Environment.TickCount;
            if (nCode >= 0 && Volatile.Read(ref _stopped) == 0)
            {
                int msg = (int)wParam;
                RawInputKind? kind = msg switch
                {
                    WM_KEYDOWN or WM_SYSKEYDOWN => RawInputKind.KeyDown,
                    WM_KEYUP or WM_SYSKEYUP => RawInputKind.KeyUp,
                    _ => null,
                };
                if (kind is { } k)
                {
                    int vk = Marshal.ReadInt32(lParam); // KBDLLHOOKSTRUCT.vkCode; nothing else is read
                    Write(new RawInputEvent(Interlocked.Increment(ref _nextId), k, Stopwatch.GetTimestamp(), VirtualKey: vk));
                }
            }
            return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        }

        public void Stop()
        {
            if (Interlocked.Exchange(ref _stopped, 1) == 1) return;
            var thread = _thread;
            if (thread is not null && thread.IsAlive)
            {
                // Wait until the thread has a queue (ThreadMain sets _ready after PeekMessage).
                _ready.Wait(TimeSpan.FromSeconds(5));
                PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
                thread.Join(TimeSpan.FromSeconds(5));
            }
            _channel.Writer.TryComplete();
        }

        public void Dispose()
        {
            Stop();
            _ready.Dispose();
        }
    }
}
