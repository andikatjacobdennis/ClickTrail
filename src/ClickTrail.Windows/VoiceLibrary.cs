using System.Runtime.InteropServices;
using System.Text;
using static ClickTrail.Windows.Interop.NativeMethods;

namespace ClickTrail.Windows;

/// <summary>
/// The library that runs the models of the natural voices. Windows has an older one with the same name for parts of its own, such as its finder of
/// faces. A program gets whichever is loaded first, for both, and with the older one the voice would end the whole program. So ClickTrail's own is
/// loaded before such a part of Windows is used (the newer one serves both), and the voice only starts when the program has the right one.
/// </summary>
internal static class VoiceLibrary
{
    private const string Name = "onnxruntime.dll", Engine = "sherpa-onnx-c-api.dll";
    private static readonly Lock Gate = new();
    private static bool _own;

    /// <summary>Where ClickTrail's own is: beside the voices' engine, in one of the folders where the runtime looks for such files. Null when there is none.</summary>
    internal static string? Own { get; } = ((AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string)?.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries) ?? [])
        .Append(AppContext.BaseDirectory).Where(f => File.Exists(Path.Combine(f, Engine)) && File.Exists(Path.Combine(f, Name))).Select(f => Path.GetFullPath(Path.Combine(f, Name))).FirstOrDefault();

    /// <summary>Loads ClickTrail's own unless one is there already. True when the voice can be used in this program.</summary>
    public static bool Load()
    {
        lock (Gate)
        {
            if (_own || Own is not { } own) return true;
            if (GetModuleHandle(Name) == IntPtr.Zero) NativeLibrary.TryLoad(own, out _);
            return _own = IsOwn(PathOf(GetModuleHandle(Name)), own);
        }
    }

    /// <summary>Whether the library that is loaded is ClickTrail's own.</summary>
    internal static bool IsOwn(string? loaded, string own) =>
        !string.IsNullOrEmpty(loaded) && string.Equals(Path.GetFullPath(loaded.StartsWith(@"\\?\", StringComparison.Ordinal) ? loaded[4..] : loaded), own, StringComparison.OrdinalIgnoreCase);

    private static string? PathOf(IntPtr module)
    {
        if (module == IntPtr.Zero) return null;
        var path = new StringBuilder(32_768);
        return GetModuleFileName(module, path, path.Capacity) > 0 ? path.ToString() : null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetModuleFileName(IntPtr module, StringBuilder path, int size);
}
