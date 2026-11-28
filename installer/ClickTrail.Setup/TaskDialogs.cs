using System.Runtime.InteropServices;

namespace ClickTrail.Setup;

/// <summary>
/// Native Windows task dialogs (the system's own wizard-style message boxes) — no UI framework, so the setup program
/// stays small. All strings are passed as unmanaged pointers, which keeps the interop blittable and trim-safe.
/// </summary>
internal static class TaskDialogs
{
    public sealed record Result(int Button, bool Checked);

    public const int IdOk = 1, IdCancel = 2, IdYes = 6, IdNo = 7, IdClose = 8;
    private const int CommonOk = 0x1, CommonYes = 0x2, CommonNo = 0x4, CommonCancel = 0x8, CommonClose = 0x20;

    [Flags]
    private enum Flags
    {
        UseHIconMain = 0x2,
        AllowCancellation = 0x8,
        UseCommandLinks = 0x10,
        ExpandFooter = 0x40,
        VerificationChecked = 0x100,
        ShowProgressBar = 0x200,
        CallbackTimer = 0x800,
        SizeToContent = 0x1000000,
    }

    public static Result Show(string title, string instruction, string content, (int Id, string Text)[] buttons,
        int defaultButton, string? checkbox = null, bool checkedByDefault = false, bool cancel = true, string? footer = null, bool warning = false)
    {
        var strings = new List<IntPtr>();
        IntPtr S(string? s)
        {
            if (s is null) return IntPtr.Zero;
            var p = Marshal.StringToHGlobalUni(s);
            strings.Add(p);
            return p;
        }
        var buttonArray = IntPtr.Zero;
        try
        {
            int size = Marshal.SizeOf<TaskDialogButton>();
            buttonArray = Marshal.AllocHGlobal(size * Math.Max(1, buttons.Length));
            for (int i = 0; i < buttons.Length; i++)
                Marshal.StructureToPtr(new TaskDialogButton { Id = buttons[i].Id, Text = S(buttons[i].Text) }, buttonArray + i * size, false);

            var flags = Flags.SizeToContent | (cancel ? Flags.AllowCancellation : 0) | (checkedByDefault ? Flags.VerificationChecked : 0)
                        | (buttons.Any(b => b.Text.Contains('\n')) ? Flags.UseCommandLinks : 0);
            var config = new TaskDialogConfig
            {
                Size = (uint)Marshal.SizeOf<TaskDialogConfig>(),
                Flags = (int)flags,
                CommonButtons = cancel ? CommonCancel : 0,
                WindowTitle = S(title),
                MainIcon = warning ? new IntPtr(-1) /* TD_WARNING_ICON */ : AppIcon(ref flags),
                MainInstruction = S(instruction),
                Content = S(content),
                ButtonCount = (uint)buttons.Length,
                Buttons = buttonArray,
                DefaultButton = defaultButton,
                VerificationText = S(checkbox),
                Footer = S(footer),
            };
            config.Flags = (int)flags;
            int hr = TaskDialogIndirect(ref config, out int pressed, out _, out bool isChecked);
            if (hr != 0) throw new COMException("The dialog could not be shown.", hr);
            return new Result(pressed, isChecked);
        }
        finally
        {
            foreach (var p in strings) Marshal.FreeHGlobal(p);
            if (buttonArray != IntPtr.Zero) Marshal.FreeHGlobal(buttonArray);
        }
    }

    public static void Message(string title, string instruction, string content, bool error = false)
    {
        var strings = new List<IntPtr>();
        IntPtr S(string s) { var p = Marshal.StringToHGlobalUni(s); strings.Add(p); return p; }
        try
        {
            var flags = Flags.SizeToContent | Flags.AllowCancellation;
            var config = new TaskDialogConfig
            {
                Size = (uint)Marshal.SizeOf<TaskDialogConfig>(),
                CommonButtons = CommonOk,
                WindowTitle = S(title),
                MainIcon = error ? new IntPtr(-2) /* TD_ERROR_ICON */ : AppIcon(ref flags),
                MainInstruction = S(instruction),
                Content = S(content),
            };
            config.Flags = (int)flags;
            _ = TaskDialogIndirect(ref config, out _, out _, out _);
        }
        finally
        {
            foreach (var p in strings) Marshal.FreeHGlobal(p);
        }
    }

    /// <summary>Shows a progress dialog while <paramref name="work"/> runs on a background thread; returns its exception, if any.</summary>
    public static Exception? Progress(string title, string instruction, Action<IProgress<int>> work)
    {
        int percent = 0;
        Exception? error = null;
        int finished = 0;
        var direct = new DirectProgress(p => Volatile.Write(ref percent, p));
        var worker = new Thread(() =>
        {
            try { work(direct); }
            catch (Exception ex) { error = ex; }
            finally { Volatile.Write(ref finished, 1); }
        }) { IsBackground = true };

        var strings = new List<IntPtr>();
        IntPtr S(string s) { var p = Marshal.StringToHGlobalUni(s); strings.Add(p); return p; }
        TaskDialogCallback callback = (hwnd, msg, wParam, lParam, data) =>
        {
            const int Created = 0, Timer = 4;
            const int SetProgress = 0x400 + 106, ClickButton = 0x400 + 102, EnableButton = 0x400 + 111;
            if (msg == Created)
            {
                SendMessage(hwnd, EnableButton, new IntPtr(IdOk), IntPtr.Zero);
                worker.Start();
            }
            else if (msg == Timer)
            {
                SendMessage(hwnd, SetProgress, new IntPtr(Volatile.Read(ref percent)), IntPtr.Zero);
                if (Volatile.Read(ref finished) == 1) SendMessage(hwnd, ClickButton, new IntPtr(IdOk), IntPtr.Zero);
            }
            return 0;
        };
        try
        {
            var flags = Flags.SizeToContent | Flags.ShowProgressBar | Flags.CallbackTimer;
            var config = new TaskDialogConfig
            {
                Size = (uint)Marshal.SizeOf<TaskDialogConfig>(),
                CommonButtons = CommonOk,
                WindowTitle = S(title),
                MainIcon = AppIcon(ref flags),
                MainInstruction = S(instruction),
                Content = S("Please wait…"),
                Callback = Marshal.GetFunctionPointerForDelegate(callback),
            };
            config.Flags = (int)flags;
            _ = TaskDialogIndirect(ref config, out _, out _, out _);
            worker.Join();
            GC.KeepAlive(callback);
            return error;
        }
        finally
        {
            foreach (var p in strings) Marshal.FreeHGlobal(p);
        }
    }

    private sealed class DirectProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    /// <summary>The setup program's own icon (the ClickTrail icon), or the information icon when it cannot be loaded.</summary>
    private static IntPtr AppIcon(ref Flags flags)
    {
        var icon = LoadImage(GetModuleHandle(null), new IntPtr(32512), 1 /* IMAGE_ICON */, 32, 32, 0);
        if (icon == IntPtr.Zero) return new IntPtr(-3); // TD_INFORMATION_ICON
        flags |= Flags.UseHIconMain;
        return icon;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct TaskDialogButton
    {
        public int Id;
        public IntPtr Text;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct TaskDialogConfig
    {
        public uint Size;
        public IntPtr Parent;
        public IntPtr Instance;
        public int Flags;
        public int CommonButtons;
        public IntPtr WindowTitle;
        public IntPtr MainIcon;
        public IntPtr MainInstruction;
        public IntPtr Content;
        public uint ButtonCount;
        public IntPtr Buttons;
        public int DefaultButton;
        public uint RadioButtonCount;
        public IntPtr RadioButtons;
        public int DefaultRadioButton;
        public IntPtr VerificationText;
        public IntPtr ExpandedInformation;
        public IntPtr ExpandedControlText;
        public IntPtr CollapsedControlText;
        public IntPtr FooterIcon;
        public IntPtr Footer;
        public IntPtr Callback;
        public IntPtr CallbackData;
        public uint Width;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int TaskDialogCallback(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, IntPtr refData);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern int TaskDialogIndirect(ref TaskDialogConfig config, out int button, out int radioButton,
        [MarshalAs(UnmanagedType.Bool)] out bool verificationChecked);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr LoadImage(IntPtr instance, IntPtr name, int type, int cx, int cy, int load);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);
}
