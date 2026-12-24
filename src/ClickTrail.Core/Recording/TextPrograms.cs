using System.Text.RegularExpressions;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Video;

namespace ClickTrail.Core.Recording;

/// <summary>Programs whose text can be kept with a step: terminals and code editors, and those the user adds.</summary>
public static class TextPrograms
{
    // Names of programs as the system gives them, not words that are shown.
    private static readonly HashSet<string> Terminals = new(StringComparer.OrdinalIgnoreCase)
    {
        "windowsterminal", "windowsterminalpreview", "wt", "cmd", "powershell", "pwsh", "conhost", "openconsole", "bash", "wsl", "mintty", "putty", "kitty",
        "alacritty", "wezterm-gui", "hyper", "tabby", "conemu", "conemu64", "securecrt", "mobaxterm", "wc3270", "tn5250", "pcsws",
    };

    private static readonly HashSet<string> Editors = new(StringComparer.OrdinalIgnoreCase)
    {
        "code", "code - insiders", "vscodium", "devenv", "notepad", "notepad++", "sublime_text", "ssms", "eclipse", "idea64", "pycharm64", "webstorm64", "clion64",
        "goland64", "phpstorm64", "rubymine64", "rider64", "datagrip64", "studio64", "zed", "cursor", "powershell_ise", "nvim-qt", "gvim", "emacs", "runemacs",
    };

    /// <summary>What kind of text a program shows; null when its text is not kept. A program the user added counts as a terminal unless it is a known editor.</summary>
    public static KeptTextKind? KindOf(string? program, IReadOnlyList<string>? added = null)
    {
        var name = ProgramNames.Normalize(program);
        return name.Length == 0 ? null
            : Editors.Contains(name) ? KeptTextKind.Code
            : Terminals.Contains(name) || ProgramNames.Contains(added, name) ? KeptTextKind.Terminal
            : null;
    }

    /// <summary>The language of the file that a window's title names ("Orders.cs - My project"); null when there is none that is known.</summary>
    public static string? LanguageOf(string? title)
    {
        foreach (var word in (title ?? "").Split(new[] { ' ', '*', '●', '•', '\t', '[', ']', '(', ')', '—', '–', '\u00A0' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int dot = word.LastIndexOf('.');
            if (dot > 0 && dot < word.Length - 1 && CodeReader.LanguageOf(word, null) is { } language) return language == "text" ? null : language;
        }
        return null;
    }
}

/// <summary>Names that say that what stands in a field is a secret, also when the program does not mark it as a password.</summary>
public static partial class SecretNames
{
    // Short words count only alone ("PIN", "Your PIN:"), not inside another word ("Shipping").
    [GeneratedRegex(@"(?<![\p{L}\p{N}])(pin|otp|cvv2?|cvc2?|csc|tan|pwd|pass|puk|mfa|2fa)(?![\p{L}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Alone();

    [GeneratedRegex("""
        pass ?(word|code|phrase|key)|passwort|kennwort|security ?code|secret|api ?key|access ?key|private ?key|token|one ?time|verification ?code|
        contraseñ|clave ?secreta|mot ?de ?passe|senha|palavra ?passe|wachtwoord|hasło|парол|密码|密碼|暗証|パスワード|비밀번호|lösenord|adgangskode|passord|
        salasana|parola|heslo|şifre|jelszó|mật ?khẩu|รหัสผ่าน|كلمة ?المرور|كلمة ?السر|סיסמ|पासवर्ड|κωδικ
        """, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Anywhere();

    // "txtPin", "user_pwd" and "PASSWORD-BOX" are read as words.
    [GeneratedRegex(@"(?<=[\p{Ll}\p{N}])(?=\p{Lu})|[_\-.]+")] private static partial Regex Joints();

    public static bool Says(params string?[] names) => names.Any(n =>
    {
        if (string.IsNullOrWhiteSpace(n)) return false;
        var words = Joints().Replace(n, " ");
        return Alone().IsMatch(words) || Anywhere().IsMatch(words) || Anywhere().IsMatch(words.Replace(" ", "", StringComparison.Ordinal));
    });
}
