using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using StepsRecorder.Core.Input;
using StepsRecorder.Core.Model;
using StepsRecorder.Core.Recording;
using static StepsRecorder.Windows.Interop.NativeMethods;

namespace StepsRecorder.Windows;

/// <summary>
/// Global input observation through WH_MOUSE_LL / WH_KEYBOARD_LL hooks on a dedicated message-loop thread.
/// The callbacks only copy a few integers into a bounded channel and return; all processing happens elsewhere.
/// Keyboard events carry virtual-key codes only (no characters, no scan-code translation), and the grouper
/// discards everything that is typing.
/// </summary>
public sealed class LowLevelInputObservationService : IInputObservationService
{
    public IInputObservationRun Start() => HookRun.Start();

    internal sealed class HookRun : IInputObservationRun
    {
        public const int QueueCapacity = 4096;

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

        private HookRun()
        {
            _mouseProc = MouseProc;
            _keyboardProc = KeyboardProc;
        }

        public ChannelReader<RawInputEvent> Events => _channel.Reader;
        public int DroppedEvents => Volatile.Read(ref _dropped);
        internal bool HooksInstalled => _mouseHook != IntPtr.Zero && _keyboardHook != IntPtr.Zero;

        public static HookRun Start()
        {
            var run = new HookRun();
            run._thread = new Thread(run.ThreadMain) { IsBackground = true, Name = "StepsRecorder input hooks" };
            run._thread.Start();
            if (!run._ready.Wait(TimeSpan.FromSeconds(5)))
            {
                run.Stop();
                throw new InvalidOperationException("Input observation did not start in time.");
            }
            if (!run.HooksInstalled)
            {
                int err = run._installError;
                run.Stop();
                throw new InvalidOperationException($"Global input hooks could not be installed (Win32 error {err}).");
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
            _ready.Set();
            try
            {
                if (HooksInstalled)
                {
                    while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
                    {
                        _ = msg;
                    }
                }
            }
            finally
            {
                if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
                if (_keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(_keyboardHook);
                _mouseHook = _keyboardHook = IntPtr.Zero;
                _channel.Writer.TryComplete();
            }
        }

        private void Write(in RawInputEvent e)
        {
            if (!_channel.Writer.TryWrite(e)) Interlocked.Increment(ref _dropped);
        }

        private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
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
                }
                if (kind is { } k)
                {
                    var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    int delta = k == RawInputKind.MouseWheel ? (short)(info.mouseData >> 16) : 0;
                    Write(new RawInputEvent(Interlocked.Increment(ref _nextId), k, Stopwatch.GetTimestamp(), button,
                        new PixelPoint(info.pt.X, info.pt.Y), delta));
                }
            }
            return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        }

        private IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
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
