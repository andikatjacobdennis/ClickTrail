namespace ClickTrail.Core.Input;

/// <summary>
/// Virtual-key classification and naming. Names follow a US keyboard; what is printed on the keys with signs elsewhere is
/// told by <see cref="Recording.IKeySigns"/>.
/// </summary>
public static class KeyNames
{
    public const int VK_BACK = 0x08, VK_TAB = 0x09, VK_RETURN = 0x0D, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12,
        VK_PAUSE = 0x13, VK_CAPITAL = 0x14, VK_ESCAPE = 0x1B, VK_SPACE = 0x20, VK_PRIOR = 0x21, VK_NEXT = 0x22, VK_END = 0x23,
        VK_HOME = 0x24, VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28, VK_SNAPSHOT = 0x2C, VK_INSERT = 0x2D,
        VK_DELETE = 0x2E, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_APPS = 0x5D, VK_F1 = 0x70, VK_F24 = 0x87,
        VK_NUMLOCK = 0x90, VK_SCROLL = 0x91,
        VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1, VK_LCONTROL = 0xA2, VK_RCONTROL = 0xA3, VK_LMENU = 0xA4, VK_RMENU = 0xA5;

    public static bool IsModifier(int vk) => vk is VK_SHIFT or VK_CONTROL or VK_MENU or VK_LSHIFT or VK_RSHIFT
        or VK_LCONTROL or VK_RCONTROL or VK_LMENU or VK_RMENU or VK_LWIN or VK_RWIN;

    /// <summary>Lock keys only toggle state; they are never steps.</summary>
    public static bool IsLockKey(int vk) => vk is VK_CAPITAL or VK_NUMLOCK or VK_SCROLL;

    /// <summary>Keys that are meaningful on their own (navigation, function and command keys).</summary>
    public static bool IsNavigationOrCommand(int vk) =>
        vk is VK_RETURN or VK_TAB or VK_ESCAPE or VK_PRIOR or VK_NEXT or VK_END or VK_HOME or VK_LEFT or VK_UP
            or VK_RIGHT or VK_DOWN or VK_INSERT or VK_DELETE or VK_APPS or VK_SNAPSHOT or VK_PAUSE
        || vk is >= VK_F1 and <= VK_F24;

    /// <summary>Keys with a sign: which one is printed on them is another one from country to country.</summary>
    public static bool IsSign(int vk) => vk is >= 0xBA and <= 0xC2 or >= 0xDB and <= 0xDF or 0xE2;

    public static string Name(int vk)
    {
        switch (vk)
        {
            case VK_BACK: return "Backspace";
            case VK_TAB: return "Tab";
            case VK_RETURN: return "Enter";
            case VK_PAUSE: return "Pause";
            case VK_ESCAPE: return "Esc";
            case VK_SPACE: return "Space";
            case VK_PRIOR: return "Page Up";
            case VK_NEXT: return "Page Down";
            case VK_END: return "End";
            case VK_HOME: return "Home";
            case VK_LEFT: return "Left";
            case VK_UP: return "Up";
            case VK_RIGHT: return "Right";
            case VK_DOWN: return "Down";
            case VK_SNAPSHOT: return "Print Screen";
            case VK_INSERT: return "Insert";
            case VK_DELETE: return "Delete";
            case VK_APPS: return "Menu";
            case VK_LWIN:
            case VK_RWIN: return "Windows";
            case 0x6A: return "Num *";
            case 0x6B: return "Num +";
            case 0x6D: return "Num -";
            case 0x6E: return "Num .";
            case 0x6F: return "Num /";
            case 0xBA: return ";";
            case 0xBB: return "=";
            case 0xBC: return ",";
            case 0xBD: return "-";
            case 0xBE: return ".";
            case 0xBF: return "/";
            case 0xC0: return "`";
            case 0xDB: return "[";
            case 0xDC: return "\\";
            case 0xDD: return "]";
            case 0xDE: return "'";
        }
        if (vk is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A) return ((char)vk).ToString();
        if (vk is >= 0x60 and <= 0x69) return "Num " + (vk - 0x60);
        if (vk is >= VK_F1 and <= VK_F24) return "F" + (vk - VK_F1 + 1);
        return "Key 0x" + vk.ToString("X2");
    }
}
