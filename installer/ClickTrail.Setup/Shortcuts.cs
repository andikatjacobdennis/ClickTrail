using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace ClickTrail.Setup;

/// <summary>
/// Creates .lnk shortcuts through the Windows shell link object, using source-generated COM interop so it keeps working
/// in the trimmed single-file setup (reflection-based built-in COM is switched off by trimming).
/// </summary>
internal static partial class Shortcuts
{
    private static readonly Guid ClsidShellLink = new("00021401-0000-0000-C000-000000000046");
    private static readonly Guid IidUnknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly StrategyBasedComWrappers Wrappers = new();

    public static void Create(string shortcutPath, string target, string workingDirectory, string description)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(shortcutPath)!);
        var obj = CreateShellLink();
        var link = (IShellLinkW)obj;
        link.SetPath(target);
        link.SetWorkingDirectory(workingDirectory);
        link.SetDescription(description);
        link.SetIconLocation(target, 0);
        ((IPersistFile)obj).Save(shortcutPath, true);
    }

    /// <summary>Reads a shortcut's target (used by tests and upgrade checks).</summary>
    public static string ReadTarget(string shortcutPath)
    {
        var obj = CreateShellLink();
        ((IPersistFile)obj).Load(shortcutPath, 0);
        var buffer = Marshal.AllocHGlobal(2048);
        try
        {
            ((IShellLinkW)obj).GetPath(buffer, 1024, IntPtr.Zero, 0);
            return Marshal.PtrToStringUni(buffer) ?? "";
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static object CreateShellLink()
    {
        _ = CoInitializeEx(IntPtr.Zero, 0x2 /* COINIT_APARTMENTTHREADED */); // S_FALSE / changed mode are fine
        int hr = CoCreateInstance(ClsidShellLink, IntPtr.Zero, 0x1 /* CLSCTX_INPROC_SERVER */, IidUnknown, out var unknown);
        Marshal.ThrowExceptionForHR(hr);
        try
        {
            return Wrappers.GetOrCreateObjectForComInstance(unknown, CreateObjectFlags.None);
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(IntPtr reserved, int coInit);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, IntPtr outer, int context, in Guid iid, out IntPtr instance);

    // Full vtable order of IShellLinkW; unused methods keep simple signatures only to hold their slots.
    [GeneratedComInterface, Guid("000214F9-0000-0000-C000-000000000046")]
    internal partial interface IShellLinkW
    {
        void GetPath(IntPtr file, int max, IntPtr findData, int flags);
        void GetIDList(out IntPtr idList);
        void SetIDList(IntPtr idList);
        void GetDescription(IntPtr name, int max);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory(IntPtr dir, int max);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments(IntPtr args, int max);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation(IntPtr iconPath, int max, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string relPath, int reserved);
        void Resolve(IntPtr hwnd, int flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    // IPersistFile, flattened with its base IPersist (GetClassID comes first in the vtable).
    [GeneratedComInterface, Guid("0000010b-0000-0000-C000-000000000046")]
    internal partial interface IPersistFile
    {
        void GetClassID(out Guid classId);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string fileName, int mode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string fileName, [MarshalAs(UnmanagedType.Bool)] bool remember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string fileName);
        void GetCurFile(out IntPtr fileName);
    }
}
