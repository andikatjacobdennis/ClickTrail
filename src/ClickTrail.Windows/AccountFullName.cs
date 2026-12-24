using System.Runtime.InteropServices;

namespace ClickTrail.Windows;

/// <summary>
/// The full name of the person signed in ("Ada Example"), which Windows knows beside the sign-in name. It is only looked
/// for in guides, never written down.
/// </summary>
internal static class AccountFullName
{
    private const int DisplayName = 3, FullNameLevel = 10;

    public static string? Get()
    {
        try
        {
            // An account of an organisation.
            uint size = 0;
            GetUserNameExW(DisplayName, null, ref size);
            if (size is > 1 and < 1024)
            {
                var name = new char[size];
                if (GetUserNameExW(DisplayName, name, ref size) && size > 0) return new string(name, 0, (int)size).TrimEnd('\0');
            }
            // An account of this computer.
            if (NetUserGetInfo(null, Environment.UserName, FullNameLevel, out nint info) != 0 || info == 0) return null;
            try { return Marshal.PtrToStringUni(Marshal.PtrToStructure<UserInfo>(info).FullName) is { Length: > 0 } full ? full : null; }
            finally { NetApiBufferFree(info); }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or ArgumentException) { return null; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UserInfo { public nint Name, Comment, UserComment, FullName; }

    [DllImport("secur32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool GetUserNameExW(int format, [Out] char[]? name, ref uint size);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int NetUserGetInfo(string? server, string user, int level, out nint info);

    [DllImport("netapi32.dll", ExactSpelling = true)]
    private static extern int NetApiBufferFree(nint buffer);
}
