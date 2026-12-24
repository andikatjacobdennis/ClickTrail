using System.Windows.Input;
using ClickTrail.Windows;

namespace ClickTrail.Presentation.Services;

/// <summary>Something a window can do: its name, its keys and what it does. The menus, the keys, the command palette and the list of shortcuts are all made from lists of these.</summary>
/// <param name="Keys">The usual keys, as people write them ("Ctrl+S", "J"); empty for none. Several ways are separated by " or ".</param>
/// <param name="Stays">Its keys mean the same in every program, or in every text box, so they cannot be changed.</param>
public sealed record WindowAction(string Id, string Group, string Title, string Keys, string About, bool Stays = false)
{
    public IEnumerable<string> Ways => KeyText.Ways(Keys);
}

/// <summary>Keys as text: what was pressed, one way of writing it, how it is shown, and whether it can be a shortcut at all.</summary>
public static class KeyText
{
    /// <summary>Signs by the name of their key, on the keyboard the usual keys were chosen for.</summary>
    private static readonly (Key Key, string Name, string Sign)[] Signs =
    {
        (Key.OemPlus, "Plus", "="), (Key.OemMinus, "Minus", "-"), (Key.OemComma, "OemComma", ","), (Key.OemPeriod, "OemPeriod", "."), (Key.Oem2, "OemQuestion", "/"), (Key.Oem1, "OemSemicolon", ";"),
        (Key.Oem3, "OemTilde", "`"), (Key.Oem4, "OemOpenBrackets", "["), (Key.Oem5, "OemPipe", "\\"), (Key.Oem6, "OemCloseBrackets", "]"), (Key.Oem7, "OemQuotes", "'"), (Key.Oem102, "OemBackslash", "<"),
    };

    private static readonly (string Name, string Shown)[] Words =
    {
        ("PageUp", "Page Up"), ("PageDown", "Page Down"), ("Escape", "Esc"), ("Back", "Backspace"), ("Multiply", "Num *"), ("Divide", "Num /"), ("Decimal", "Num ."), ("Apps", "Menu"),
    };

    public static IEnumerable<string> Ways(string? keys) => (keys ?? "").Split(" or ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The keys that are down, as they are kept: "Ctrl+Shift+S". Null while only Ctrl, Alt, Shift or the Windows key is held.</summary>
    public static string? Of(Key key, ModifierKeys held) => Name(key) is { } name ? Held(held) + name : null;

    private static string Held(ModifierKeys held) => (held.HasFlag(ModifierKeys.Windows) ? "Win+" : "") + (held.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") + (held.HasFlag(ModifierKeys.Alt) ? "Alt+" : "") + (held.HasFlag(ModifierKeys.Shift) ? "Shift+" : "");

    private static string? Name(Key key) => key switch
    {
        Key.None or Key.System or Key.ImeProcessed or Key.DeadCharProcessed or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin
            or Key.CapsLock or Key.NumLock or Key.Scroll => null,
        Key.Add => "Plus",
        Key.Subtract => "Minus",
        Key.Prior => "PageUp",
        Key.Next => "PageDown",
        Key.Return => "Enter",
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => ((char)('0' + (key - Key.NumPad0))).ToString(),
        _ => Signs.FirstOrDefault(s => s.Key == key).Name ?? key.ToString(),
    };

    /// <summary>One way of writing for keys that were written by hand: "shift + ctrl + /" is "Ctrl+Shift+OemQuestion". Null when they are no keys.</summary>
    public static string? Normal(string? keys)
    {
        if (string.IsNullOrWhiteSpace(keys)) return null;
        string text = keys.Trim();
        // "Ctrl++": the last sign is the key.
        string? last = text.Length > 1 && text[^1] == '+' && text.TrimEnd('+', ' ').Length < text.Length - 1 ? "Plus" : null;
        var parts = text.TrimEnd('+', ' ').Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        var held = ModifierKeys.None;
        foreach (var part in parts)
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control": held |= ModifierKeys.Control; break;
                case "alt": held |= ModifierKeys.Alt; break;
                case "shift": held |= ModifierKeys.Shift; break;
                case "win" or "windows": held |= ModifierKeys.Windows; break;
                default:
                    if (last is not null) return null;
                    last = Known(part);
                    if (last is null) return null;
                    break;
            }
        }
        return last is null ? null : Held(held) + last;
    }

    private static string? Known(string part)
    {
        if (part.Length == 1)
        {
            if (char.IsAsciiLetterOrDigit(part[0])) return part.ToUpperInvariant();
            return Signs.FirstOrDefault(s => s.Sign == part).Name;
        }
        foreach (var (name, shown) in Words) if (Same(part, name) || Same(part, shown)) return name;
        foreach (var s in Signs) if (Same(part, s.Name)) return s.Name;
        if (Same(part, "Enter")) return "Enter";
        return !char.IsDigit(part[0]) && Enum.TryParse<Key>(part, true, out var key) ? Name(key) : null;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// What stands on the keys of a keyboard in the language of the windows: a German one has "Strg" and "Entf". They are one text, so that the
    /// key "Delete" is not mixed up with the command.
    /// </summary>
    private static string Printed(string name) => ClickTrail.Core.Text.KeyPrints.Of(name, ClickTrail.Core.Text.AppWords.Words);

    /// <summary>Keys as they are shown, with what is printed on this keyboard: "Ctrl+/".</summary>
    /// <param name="here">False for the signs of the keyboard the usual keys were chosen for, as the user guide names them.</param>
    public static string Shown(string? keys, bool here = true) => string.Join(T(" or "), Ways(keys).Select(way =>
    {
        int at = way.LastIndexOf('+', Math.Max(0, way.Length - 2));
        string held = at < 0 ? "" : string.Concat(way[..at].Split('+').Select(k => Printed(k) + "+")), name = way[(at + 1)..];
        if (name == "Plus") return held + "+";
        if (name == "Minus") return held + "-";
        if (Signs.FirstOrDefault(s => s.Name == name) is { Name: not null } sign)
        {
            string printed = here ? KeySigns.Of(KeyInterop.VirtualKeyFromKey(sign.Key)) : sign.Sign;
            return held.Length > 0 ? held + printed : printed switch { "," => T(", (comma)"), "." => T(". (full stop)"), _ => printed };
        }
        // The last three are names of keys that work from any program.
        return held + Printed(Words.FirstOrDefault(w => w.Name == name).Shown
            ?? (name.StartsWith("NumPad", StringComparison.Ordinal) ? "Num " + name[6..] : name switch { "PrintScreen" => "Print Screen", "ScrollLock" => "Scroll Lock", _ => name }));
    }));

    /// <summary>Why these keys cannot be given to a command of a window; null when they can.</summary>
    /// <param name="letters">Whether a letter alone can be a shortcut: in the video editor it can, because it counts only outside the text boxes.</param>
    public static string? Problem(string keys, bool letters)
    {
        string shown = Shown(keys), name = keys[(keys.LastIndexOf('+', Math.Max(0, keys.Length - 2)) + 1)..];
        bool ctrl = keys.Contains("Ctrl+", StringComparison.Ordinal), alt = keys.Contains("Alt+", StringComparison.Ordinal);
        if (keys.StartsWith("Win+", StringComparison.Ordinal)) return T("Keys with the Windows key belong to Windows. Choose others.");
        if (name == "Escape") return T("Esc leaves things as they are everywhere in ClickTrail. Choose other keys.");
        if (name == "Tab") return T($"{shown} goes from one part of the window to the next. Choose other keys.");
        if (name is "Enter" or "Back" && !ctrl && !alt) return T($"{shown} is needed where the cursor is. Hold Ctrl or Alt with it.");
        if (keys is "Alt+F4" or "Alt+Space" or "F10" or "Shift+F10") return T($"{shown} belongs to the window itself. Choose other keys.");
        switch (keys)
        {
            case "Ctrl+C": return T($"{shown} is for text: it copies. Choose other keys.");
            case "Ctrl+X": return T($"{shown} is for text: it cuts. Choose other keys.");
            case "Ctrl+V": return T($"{shown} is for text: it puts in what was copied. Choose other keys.");
            case "Ctrl+A": return T($"{shown} is for text: it selects all. Choose other keys.");
        }
        bool function = name.Length > 1 && name[0] == 'F' && name[1..].All(char.IsDigit);
        return letters || ctrl || alt || function ? null : T($"{shown} alone is typed into the texts. Hold Ctrl or Alt with it, or use a function key.");
    }

    /// <summary>The keys for a shortcut that works from any program, as <see cref="Core.Settings.KeyCombo"/> writes them; null while only Ctrl, Alt, Shift or the Windows key is held.</summary>
    public static string? FromAnyProgram(Key key, ModifierKeys held)
    {
        string? name = key switch
        {
            >= Key.NumPad0 and <= Key.NumPad9 => "NumPad" + (key - Key.NumPad0),
            Key.Back => "Backspace",
            Key.Snapshot => "PrintScreen",
            Key.Scroll => "ScrollLock",
            _ => Name(key),
        };
        if (name is null) return null;
        string text = (held.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") + (held.HasFlag(ModifierKeys.Alt) ? "Alt+" : "") + (held.HasFlag(ModifierKeys.Shift) ? "Shift+" : "") + (held.HasFlag(ModifierKeys.Windows) ? "Win+" : "") + name;
        return Core.Settings.KeyCombo.Parse(text)?.ToString() ?? text;
    }
}

/// <summary>
/// The keys of one window's commands: the usual ones, and in their place those the user chose. Settings that were written by hand can hold
/// anything, so what cannot be used is left out, and no keys mean two things.
/// </summary>
public sealed class KeyMap
{
    /// <summary>The two windows, as their names stand before a command's in the settings: "main.save", "editor.split".</summary>
    public const string Main = "main", Editor = "editor";

    private readonly Dictionary<string, WindowAction> _byKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _keys = new(StringComparer.Ordinal);
    private readonly HashSet<string> _own = new(StringComparer.Ordinal);
    private readonly IReadOnlyDictionary<string, string> _all;
    private readonly string _window;

    public KeyMap(string window, IReadOnlyList<WindowAction> actions, IReadOnlyDictionary<string, string>? own = null)
    {
        (_window, Actions, _all) = (window, actions, own ?? new Dictionary<string, string>());
        foreach (var a in actions.Where(a => a.Stays)) Give(a, a.Ways);
        foreach (var a in actions.Where(a => !a.Stays))
        {
            if (!_all.TryGetValue(Named(a.Id), out var chosen) || chosen is null) continue;
            var ways = KeyText.Ways(chosen).Select(KeyText.Normal).Where(w => w is not null && KeyText.Problem(w, HasLetters) is null).Select(w => w!).ToList();
            if (ways.Count == 0 && chosen.Trim().Length > 0) continue;     // nothing in it can be used: the usual keys stay
            _own.Add(a.Id);
            Give(a, ways);
        }
        foreach (var a in actions.Where(a => !a.Stays && !_own.Contains(a.Id))) Give(a, a.Ways);
    }

    public IReadOnlyList<WindowAction> Actions { get; }

    /// <summary>Whether a letter alone can be a shortcut in this window.</summary>
    public bool HasLetters => _window == Editor;

    /// <summary>A command's keys as they are shown, for menus and tooltips: {Binding Keys[save]}. Empty when it has none.</summary>
    public string this[string id] => KeyText.Shown(Of(id));

    /// <summary>A command's keys as they are kept.</summary>
    public string Of(string id) => _keys.GetValueOrDefault(id, "");

    /// <summary>Whether the user chose the keys of this command.</summary>
    public bool IsOwn(string id) => _own.Contains(id);

    /// <summary>The command of the keys that were pressed; null when there is none.</summary>
    public WindowAction? For(Key key, ModifierKeys held) => KeyText.Of(key, held) is { } keys ? UsedBy(keys) : null;

    public WindowAction? UsedBy(string keys) => _byKeys.GetValueOrDefault(keys);

    /// <summary>The settings with these keys for a command; a command that had them loses them. Empty keys take its keys away.</summary>
    public IReadOnlyDictionary<string, string> With(string id, string keys)
    {
        var own = Copy();
        if (keys.Length > 0) Free(own, keys, id);
        own[Named(id)] = keys;
        return Told(own);
    }

    /// <summary>The settings with a command's usual keys; a command that was given one of them since loses it again.</summary>
    public IReadOnlyDictionary<string, string> Usual(string id)
    {
        var own = Copy();
        foreach (var way in Action(id).Ways) Free(own, way, id);
        own.Remove(Named(id));
        return Told(own);
    }

    /// <summary>The settings with all usual keys of this window.</summary>
    public IReadOnlyDictionary<string, string> AllUsual() => _all.Where(k => !k.Key.StartsWith(_window + ".", StringComparison.Ordinal)).ToDictionary(k => k.Key, k => k.Value, StringComparer.Ordinal);

    /// <summary>Whether two sets of chosen keys are the same.</summary>
    public static bool Same(IReadOnlyDictionary<string, string>? a, IReadOnlyDictionary<string, string>? b) =>
        ReferenceEquals(a, b) || (a?.Count ?? 0) == (b?.Count ?? 0) && (a is null || a.All(k => b!.TryGetValue(k.Key, out var other) && other == k.Value));

    private WindowAction Action(string id) => Actions.First(a => a.Id == id);
    private string Named(string id) => _window + "." + id;
    private SortedDictionary<string, string> Copy() => new(_all.ToDictionary(k => k.Key, k => k.Value), StringComparer.Ordinal);

    private void Give(WindowAction action, IEnumerable<string> ways) => _keys[action.Id] = string.Join(" or ", ways.Where(w => _byKeys.TryAdd(w, action)).ToList());

    private void Free(SortedDictionary<string, string> own, string keys, string but)
    {
        if (UsedBy(keys) is { Stays: false } other && other.Id != but)
            own[Named(other.Id)] = string.Join(" or ", KeyText.Ways(Of(other.Id)).Where(w => !string.Equals(w, keys, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Only what differs from the usual keys is kept, so that a later version can give a command better ones.</summary>
    private Dictionary<string, string> Told(SortedDictionary<string, string> own)
    {
        foreach (var a in Actions) if (own.TryGetValue(Named(a.Id), out var keys) && keys == a.Keys) own.Remove(Named(a.Id));
        return new Dictionary<string, string>(own, StringComparer.Ordinal);
    }
}
