using System.Runtime.InteropServices;
using ClickTrail.Core.Input;
using ClickTrail.Core.Recording;

namespace ClickTrail.Windows;

/// <summary>What is printed on a key: signs stand in other places on the keyboards of other countries.</summary>
public sealed class KeySigns : IKeySigns
{
    /// <summary>The sign of a key on the keyboard that writes into ClickTrail's own windows, such as "/"; its usual name where it has none.</summary>
    public static string Of(int virtualKey) => Printed(virtualKey, Keyboard(GetKeyboardLayout(0))) ?? KeyNames.Name(virtualKey);

    /// <summary>Each window can have its own keyboard, so the one in front is asked.</summary>
    public string? On(int virtualKey)
    {
        if (!KeyNames.IsSign(virtualKey)) return null;
        var front = GetForegroundWindow();
        var keyboard = front == IntPtr.Zero ? IntPtr.Zero : GetKeyboardLayout(GetWindowThreadProcessId(front, IntPtr.Zero));
        // A console window has none to tell.
        return Printed(virtualKey, Keyboard(keyboard == IntPtr.Zero ? GetKeyboardLayout(0) : keyboard)) is { } sign && sign != KeyNames.Name(virtualKey) ? sign : null;
    }

    private static Func<int, uint> Keyboard(IntPtr layout) => key => MapVirtualKeyEx((uint)key, 2, layout);

    /// <summary>
    /// What a keyboard has on a key. On one with other letters (Hindi, Greek, Russian) shortcuts are named by the Latin letters and signs that
    /// are printed beside them, so nothing is said there.
    /// </summary>
    /// <param name="keyboard">For a key what it writes without Shift, as the system tells it.</param>
    internal static string? Printed(int virtualKey, Func<int, uint> keyboard)
    {
        // The highest bit marks a key that waits for the next one (an accent); the sign itself is in the lower part.
        char Writes(int key) => char.ToUpperInvariant((char)(keyboard(key) & 0xFFFF));
        char sign = Writes(virtualKey);
        return Writes('A') == 'A' && sign > ' ' && !char.IsControl(sign) ? sign.ToString() : null;
    }

    [DllImport("user32.dll")] private static extern uint MapVirtualKeyEx(uint code, uint mapType, IntPtr layout);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, IntPtr process);
}
