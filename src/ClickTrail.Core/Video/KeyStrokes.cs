using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>The keyboard a video's shortcuts are named for: a PC keyboard (Ctrl, Alt) or a command-key keyboard (⌘, ⌥).</summary>
public enum KeyboardKind { Pc, Command }

/// <summary>
/// A shortcut as it is pressed: "Ctrl+Shift+S", or a sequence of groups such as "Ctrl+K, Ctrl+C" (or "Ctrl+K then
/// Ctrl+C"). Within a group the keys go down one after another, about a tenth of a second apart, and come up together;
/// the next group follows once they are up.
/// </summary>
public static class KeyStrokes
{
    /// <summary>From the shortcut's start to its first key going down: time to see the caps first.</summary>
    public const double Lead = 0.25;
    /// <summary>Between the keys of one group going down.</summary>
    public const double Between = 0.12;
    /// <summary>How long the last key of a group is held before all of the group's keys come up.</summary>
    public const double Hold = 0.22;
    /// <summary>From one group's keys coming up to the next group's first key going down.</summary>
    public const double NextGroup = 0.4;
    /// <summary>How long a shortcut stays on screen after its keys come up, unless it has its own end.</summary>
    public const double KeepSeconds = 2.5;

    // "then" between groups is a comma; "Ctrl+," is the comma key.
    private static string Normal(string text) =>
        text.Replace("+,", "+Comma", StringComparison.Ordinal).Replace(" then ", ",", StringComparison.OrdinalIgnoreCase);

    /// <summary>One key of a shortcut: its name as written, the group it is in, and when it goes down and comes up.</summary>
    public sealed record Key(string Name, int Group, double Down, double Up);

    /// <summary>The groups of a shortcut and the keys of each, as written (empty names left out).</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Groups(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<IReadOnlyList<string>>();
        var groups = new List<IReadOnlyList<string>>();
        foreach (var part in Normal(text).Split(',', StringSplitOptions.TrimEntries))
        {
            // "Ctrl++" and "Ctrl+Plus" both mean the plus key, and "Num +" the one beside the numbers.
            string group = part.EndsWith("++", StringComparison.Ordinal) ? part[..^2] + "+Plus" : part.EndsWith("Num +", StringComparison.OrdinalIgnoreCase) ? part[..^1] + "Plus" : part;
            var keys = group.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (keys.Length > 0) groups.Add(keys);
        }
        return groups;
    }

    /// <summary>
    /// What a problem with a shortcut is, or null: every group needs a key, and a group holds up to five keys
    /// (four held, then one pressed).
    /// </summary>
    public static string? Problem(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "needs \"text\": the keys, such as \"Ctrl+S\" or \"Ctrl+K, Ctrl+C\"";
        var parts = Normal(text).Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length > 4) return "shows up to 4 groups of keys at once";
        foreach (var part in parts)
        {
            if (part.Length == 0 || (part.Trim('+').Length == 0 && part != "+")) return $"has an empty group of keys in \"{text}\"";
            if (part.Contains("+ +", StringComparison.Ordinal) || (part.Contains("++", StringComparison.Ordinal) && !part.EndsWith("++", StringComparison.Ordinal)))
                return $"has a key with no name in \"{text}\" (write the plus key as \"Plus\")";
        }
        if (Groups(text).Any(g => g.Count > 5)) return "holds up to 5 keys in a group";
        return null;
    }

    /// <summary>When each key of a shortcut goes down and comes up, from <paramref name="start"/> (seconds into the scene).</summary>
    public static IReadOnlyList<Key> Plan(string? text, double start)
    {
        var keys = new List<Key>();
        double t = start + Lead;
        var groups = Groups(text);
        for (int g = 0; g < groups.Count; g++)
        {
            double first = t;
            double last = first + (groups[g].Count - 1) * Between;
            double up = last + Hold;
            for (int k = 0; k < groups[g].Count; k++) keys.Add(new Key(groups[g][k], g, first + k * Between, up));
            t = up + NextGroup;
        }
        return keys;
    }

    /// <summary>When the last key of a shortcut comes up (its start when it has no keys).</summary>
    public static double Done(string? text, double start) => Plan(text, start).Select(k => k.Up).DefaultIfEmpty(start).Max();

    /// <summary>
    /// The words on a key's cap for the keyboard: symbols where they read better (arrows, Enter, Tab, Backspace, Shift),
    /// "Mod" as Ctrl on a PC keyboard and ⌘ on a command-key keyboard, and each keyboard's own names for its
    /// modifiers (Alt or ⌥ Option, Ctrl or ⌃ Control). Other keys show as written, a single letter in capitals.
    /// </summary>
    public static string Cap(string name, KeyboardKind keyboard)
    {
        bool command = keyboard == KeyboardKind.Command;
        switch (name.ToLowerInvariant())
        {
            case "mod": return command ? "⌘" : "Ctrl";
            case "cmd" or "command" or "meta": return command ? "⌘" : "Ctrl";
            case "ctrl" or "control": return command ? "⌃ Control" : "Ctrl";
            case "alt" or "option" or "opt": return command ? "⌥ Option" : "Alt";
            case "shift": return "⇧ Shift";
            case "enter" or "return": return command ? "Return ↩" : "Enter ↵";
            case "tab": return "Tab ⇥";
            case "backspace": return command ? "Delete ⌫" : "⌫ Backspace";
            case "del" or "delete": return command ? "⌦ Delete" : "Delete";
            case "esc" or "escape": return "Esc";
            case "space" or "spacebar": return "Space";
            case "up": return "↑";
            case "down": return "↓";
            case "left": return "←";
            case "right": return "→";
            case "pageup" or "pgup": return "Page Up";
            case "pagedown" or "pgdn": return "Page Down";
            case "plus": return "+";
            case "num plus": return "Num +";
            case "minus": return "−";
            case "comma": return ",";
            case "capslock": return "⇪ Caps Lock";
        }
        // A key named as on a keyboard elsewhere ("Umschalt") has its sign too, beside the name as it was written.
        return Text.KeysElsewhere.Known(name) switch
        {
            "SHIFT" => "⇧ " + name, "ENTER" => name + " ↵", "BACKSPACE" => "⌫ " + name, "LEFT" => "←", "RIGHT" => "→", "UP" => "↑", "DOWN" => "↓",
            _ => name.Length == 1 ? name.ToUpper(CultureInfo.InvariantCulture) : name,
        };
    }
}
