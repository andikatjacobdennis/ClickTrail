using System.Text.RegularExpressions;

namespace ClickTrail.Core.Text;

/// <summary>What stands on the keys of a keyboard in a language: a German one has "Strg" and "Entf". ClickTrail itself keeps the English names.</summary>
public static partial class KeyPrints
{
    // One text each, so that the key "Delete" is not mixed up with the command.
    private const string Names = "Ctrl, Alt, Shift, Win, Enter, Esc, Tab, Space, Backspace, Delete, Insert, Home, End, Page Up, Page Down, Left, Right, Up, Down, Menu, Num";
    private const string Spoken = "Control, Alt, Shift, Windows, Enter, Escape, Tab, Space, Backspace, Delete, Insert, Home, End, Page Up, Page Down, Left, Right, Up, Down, Menu, Num";
    // The signs that are printed on keys somewhere, and how a voice says each of them.
    private static readonly string[] Signs = "+ - = , . / \\ ; ' ` [ ] # < : * ^ ! $ ) ´ ~ ² º ¡".Split(' ');
    private const string SpokenSigns = "Plus, Minus, Equals, Comma, Full stop, Slash, Backslash, Semicolon, Quote, Backquote, Left bracket, Right bracket, Hash, Less than, Colon, Star, Caret, Exclamation mark, Dollar, Right parenthesis, Acute accent, Tilde, Superscript two, Ordinal sign, Inverted exclamation mark";

    /// <summary>The name of one key: "Delete", or "Num *" for one in the block of numbers.</summary>
    public static string Of(string name, LanguageWords words) => name == "Print Screen" ? words.T("Print Screen") : In(name, words.T(Names));

    /// <summary>Keys as they are written in a guide: "Ctrl+K, Ctrl+C", in any language.</summary>
    public static string Chord(string keys, LanguageWords words)
    {
        if (words.IsEnglish || keys.Length == 0) return keys;
        string here = words.T(Names), print = words.T("Print Screen");
        return Name().Replace(keys, m => m.Value == "Print Screen" ? print : In(m.Value, here));
    }

    /// <summary>The same keys for a voice that reads them aloud, without the plus signs.</summary>
    public static string Say(string keys, LanguageWords words)
    {
        string said = words.T(Spoken), print = words.T("Print Screen"), signs = words.T(SpokenSigns);
        return string.Join(", ", Video.KeyStrokes.Groups(keys).Select(g => string.Join(" ", g.Select(k => k == "Print Screen" ? print
            : k.StartsWith("Num ", StringComparison.Ordinal) && Sign(k[4..], signs) is { } sign ? In("Num", said) + " " + sign : Sign(k, signs) ?? In(k, said)))));
    }

    /// <summary>A sign's name for a voice, "Slash" for "/"; null for what is no sign.</summary>
    internal static string? Sign(string key, string names = SpokenSigns)
    {
        int at = Array.IndexOf(Signs, key switch { "Plus" => "+", "Minus" => "-", "Comma" => ",", _ => key });
        return at >= 0 && names.Split(',', StringSplitOptions.TrimEntries) is var named && named.Length == Signs.Length && named[at].Length > 0 ? named[at] : null;
    }

    private static string In(string name, string here)
    {
        string[] names = Names.Split(", "), own = here.Split(',', StringSplitOptions.TrimEntries);
        int space = name.StartsWith("Num ", StringComparison.Ordinal) ? 3 : name.Length, at = Array.IndexOf(names, name[..space]);
        return at < 0 || own.Length != names.Length || own[at].Length == 0 ? name : own[at] + name[space..];
    }

    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?:Print Screen|Page Up|Page Down|Backspace|Ctrl|Alt|Shift|Win|Enter|Esc|Tab|Space|Delete|Insert|Home|End|Left|Right|Up|Down|Menu|Num)(?![\p{L}\p{N}])")]
    private static partial Regex Name();
}
