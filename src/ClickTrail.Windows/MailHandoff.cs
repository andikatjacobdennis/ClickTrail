using System.Runtime.InteropServices;

namespace ClickTrail.Windows;

/// <summary>
/// Opens a new message in the user's mail program with a file attached (the system's simple mail interface), so the
/// user reviews and sends it themselves. Nothing is uploaded or sent by ClickTrail.
/// </summary>
public static class MailHandoff
{
    public enum Result { Opened, Cancelled, NoMailProgram }

    /// <summary>
    /// Opens the compose window. The task ends when the user sends or closes the message (or at once when there is no
    /// mail program). The call runs on its own thread and nothing waits for it, so ClickTrail keeps responding while
    /// the compose window, or the system's "no mail program" prompt, is open.
    /// </summary>
    public static Task<Result> ComposeAsync(string subject, string body, string attachment)
    {
        var done = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { done.TrySetResult(ComposeCore(subject, body, attachment)); }
            catch (Exception ex) when (ex is COMException or SEHException or ArgumentException or OutOfMemoryException) { done.TrySetResult(Result.NoMailProgram); }
        })
        { IsBackground = true, Name = "ClickTrail mail" };
        // The simple mail interface expects a single-threaded apartment, like a window's thread.
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static Result ComposeCore(string subject, string body, string attachment)
    {
        var file = new MapiFileDescW { position = -1, pathName = attachment, fileName = Path.GetFileName(attachment) };
        IntPtr files = Marshal.AllocHGlobal(Marshal.SizeOf<MapiFileDescW>());
        try
        {
            Marshal.StructureToPtr(file, files, false);
            var message = new MapiMessageW { subject = subject, noteText = body, fileCount = 1, files = files };
            int code;
            try { code = MAPISendMailW(IntPtr.Zero, IntPtr.Zero, ref message, MAPI_LOGON_UI | MAPI_DIALOG, 0); }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return Result.NoMailProgram; }
            return code switch { 0 => Result.Opened, 1 => Result.Cancelled, _ => Result.NoMailProgram };
        }
        finally
        {
            Marshal.DestroyStructure<MapiFileDescW>(files);
            Marshal.FreeHGlobal(files);
        }
    }

    private const int MAPI_LOGON_UI = 0x1, MAPI_DIALOG = 0x8;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MapiFileDescW
    {
        public int reserved, flags, position;
        public string pathName, fileName;
        public IntPtr fileType;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MapiMessageW
    {
        public int reserved;
        public string subject, noteText, messageType, dateReceived, conversationID;
        public int flags;
        public IntPtr originator;
        public int recipCount;
        public IntPtr recips;
        public int fileCount;
        public IntPtr files;
    }

    [DllImport("mapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int MAPISendMailW(IntPtr session, IntPtr uiParam, ref MapiMessageW message, int flags, int reserved);
}
