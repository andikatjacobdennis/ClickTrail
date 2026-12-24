using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Settings;

/// <summary>A key combination such as "Ctrl+Alt+F9", parsed into modifiers and a key name.</summary>
public sealed record KeyCombo(bool Ctrl, bool Alt, bool Shift, bool Win, string Key)
{
    public override string ToString() =>
        string.Join("+", new[] { Ctrl ? "Ctrl" : null, Alt ? "Alt" : null, Shift ? "Shift" : null, Win ? "Win" : null, Key }.Where(p => p is not null));

    private static readonly HashSet<string> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        "Home", "End", "PageUp", "PageDown", "Insert", "Delete", "Pause", "Space", "Up", "Down", "Left", "Right",
        "Tab", "Enter", "Backspace", "PrintScreen", "ScrollLock", "NumPad0", "NumPad1", "NumPad2", "NumPad3", "NumPad4",
        "NumPad5", "NumPad6", "NumPad7", "NumPad8", "NumPad9",
    };

    /// <summary>Parses "ctrl + alt + f9" style text. Null when it is not a usable global shortcut.</summary>
    public static KeyCombo? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        bool ctrl = false, alt = false, shift = false, win = false;
        string? key = null;
        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl" or "control": ctrl = true; break;
                case "alt": alt = true; break;
                case "shift": shift = true; break;
                case "win" or "windows": win = true; break;
                default:
                    if (key is not null) return null; // two keys
                    key = NormalizeKey(raw);
                    if (key is null) return null;
                    break;
            }
        }
        if (key is null) return null;
        bool function = key.StartsWith('F') && key.Length > 1 && key[1..].All(char.IsDigit);
        // Without Ctrl, Alt or Win a global shortcut would steal ordinary typing (function keys alone are allowed).
        if (!ctrl && !alt && !win && !function) return null;
        return new KeyCombo(ctrl, alt, shift, win, key);
    }

    private static string? NormalizeKey(string raw)
    {
        if (raw.Length == 1 && char.IsLetterOrDigit(raw[0]) && raw[0] < 128) return raw.ToUpperInvariant();
        if ((raw[0] is 'f' or 'F') && int.TryParse(raw[1..], out int n) && n is >= 1 and <= 24) return "F" + n;
        var named = Named.FirstOrDefault(k => string.Equals(k, raw, StringComparison.OrdinalIgnoreCase));
        return named;
    }
}

/// <summary>The five global shortcuts, changeable in Settings.</summary>
public sealed record GlobalShortcuts
{
    public string StartOrResume { get; init; } = "Ctrl+Alt+F9";
    public string Pause { get; init; } = "Ctrl+Alt+F10";
    public string Stop { get; init; } = "Ctrl+Alt+F11";
    public string Comment { get; init; } = "Ctrl+Alt+F12";
    public string CaptureNow { get; init; } = "Ctrl+Alt+F8";

    public static GlobalShortcuts Defaults { get; } = new();

    public IEnumerable<(string Action, string Keys)> All() => new[]
    {
        (T("Start or resume"), StartOrResume), (T("Pause"), Pause), (T("Stop"), Stop), (T("Comment"), Comment), (T("Screenshot now"), CaptureNow),
    };

    public IEnumerable<string> Validate()
    {
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (action, keys) in All())
        {
            var combo = KeyCombo.Parse(keys);
            if (combo is null)
            {
                yield return T($"\"{keys}\" is not a usable shortcut for {action}. Use Ctrl, Alt or Win with a key, for example Ctrl+Alt+F9.");
                continue;
            }
            var text = combo.ToString();
            if (seen.TryGetValue(text, out var other)) yield return T($"{action} and {other} both use {Text.KeyPrints.Chord(text, Words)}.");
            else seen[text] = action;
        }
    }
}
