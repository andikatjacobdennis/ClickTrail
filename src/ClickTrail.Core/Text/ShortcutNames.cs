using ClickTrail.Core.Settings;
using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Text;

/// <summary>Kinds of programs whose shortcuts are known.</summary>
public enum ProgramKind
{
    Other,
    Browser,
    /// <summary>A large development program where many commands take two keys, one after the other.</summary>
    ClassicIde,
    /// <summary>A code editor whose commands can all be found in one list.</summary>
    CodeEditor,
    /// <summary>The development programs that share the third large set of keys.</summary>
    ActionIde,
    /// <summary>A window for typed commands. Its programs give the keys their own meaning, so few are named.</summary>
    Terminal,
    /// <summary>The desktop and the windows with folders and files.</summary>
    Files,
    Writing,
    Tables,
    Slides,
}

/// <summary>
/// What well-known shortcuts do, in words that follow "to": "Ctrl+S" is "save". Only keys that do the same in every
/// version of a program are here; the others stay without words. A <see cref="NamingProfile"/> adds to them.
/// </summary>
public static class ShortcutNames
{
    /// <summary>Programs by the names the system gives them.</summary>
    private static readonly Dictionary<string, ProgramKind> Kinds = Programs(
        (ProgramKind.Browser, "msedge chrome firefox brave opera vivaldi chromium iexplore arc librewolf waterfox thorium"),
        (ProgramKind.ClassicIde, "devenv"),
        (ProgramKind.CodeEditor, "code|code - insiders|codium|vscodium|cursor|windsurf"),
        (ProgramKind.ActionIde, "idea64 idea rider64 rider pycharm64 pycharm webstorm64 webstorm clion64 clion phpstorm64 phpstorm goland64 goland rubymine64 rubymine datagrip64 datagrip rustrover64 studio64"),
        (ProgramKind.Terminal, "windowsterminal wt cmd conhost openconsole powershell pwsh mintty putty kitty alacritty wezterm-gui bash ubuntu"),
        (ProgramKind.Files, "explorer"),
        (ProgramKind.Writing, "winword swriter"),
        (ProgramKind.Tables, "excel scalc"),
        (ProgramKind.Slides, "powerpnt simpress"));

    private static Dictionary<string, ProgramKind> Programs(params (ProgramKind Kind, string Names)[] kinds)
    {
        var all = new Dictionary<string, ProgramKind>(StringComparer.OrdinalIgnoreCase);
        foreach (var (kind, names) in kinds)
            foreach (var name in names.Split(names.Contains('|') ? '|' : ' ', StringSplitOptions.RemoveEmptyEntries)) all[name] = kind;
        return all;
    }

    /// <summary>The kinds an author can name in a video, where no program is running.</summary>
    public static IReadOnlyDictionary<string, ProgramKind> Named { get; } = new Dictionary<string, ProgramKind>(StringComparer.OrdinalIgnoreCase)
    {
        ["any"] = ProgramKind.Other, ["browser"] = ProgramKind.Browser, ["code-editor"] = ProgramKind.CodeEditor, ["ide"] = ProgramKind.ClassicIde, ["files"] = ProgramKind.Files,
        ["terminal"] = ProgramKind.Terminal, ["writing"] = ProgramKind.Writing, ["tables"] = ProgramKind.Tables, ["slides"] = ProgramKind.Slides,
    };

    /// <summary>What kind of program a process is, by its name (or by the name of a kind).</summary>
    public static ProgramKind KindOf(string? program) => Known(program) ?? ProgramKind.Other;

    /// <summary>The kind of a program, or null when neither the program nor the kind is known.</summary>
    public static ProgramKind? Known(string? program) =>
        ProgramNames.Normalize(program) is not { Length: > 0 } name ? null : Kinds.TryGetValue(name, out var kind) || Named.TryGetValue(name, out kind) ? kind : null;

    private const string Windows = """
        Windows = open the Start menu
        Win+D = show the desktop
        Win+E = open the file manager
        Win+I = open the system's settings
        Win+L = lock the computer
        Win+R = open the Run box
        Win+S = search
        Win+V = open the clipboard history
        Win+. = choose an emoji
        Win+Tab = see all open windows
        Win+Up = make the window fill the screen
        Win+Left = put the window on the left half
        Win+Right = put the window on the right half
        Win+Shift+S = take a picture of part of the screen
        Win+Print Screen = save a picture of the screen
        Print Screen = take a picture of the screen
        Alt+Tab = switch to another window
        Alt+F4 = close the window
        Ctrl+Shift+Esc = open the task manager
        """;

    private const string Usual = """
        Ctrl+A = select everything
        Ctrl+C = copy
        Ctrl+X = cut
        Ctrl+V = paste
        Ctrl+Z = undo
        Ctrl+S = save
        Ctrl+O = open something
        Ctrl+N = start a new one
        Ctrl+P = print
        Ctrl+F = find something
        Ctrl+Home = go to the start
        Ctrl+End = go to the end
        F1 = open the help
        """;

    /// <summary>Not in every program: in some, these keys take a line away.</summary>
    private const string Redo = "Ctrl+Y = redo";

    private const string Files = """
        F2 = give it a new name
        F5 = show the folder again
        Ctrl+Shift+N = make a new folder
        Alt+Up = go to the folder above
        Alt+Left = go back
        Alt+Right = go forward
        Alt+Enter = show its properties
        Ctrl+L = go to the address bar
        Delete = delete it
        Shift+Delete = delete it for good
        """;

    private const string Browser = """
        Ctrl+N = open a new window
        Ctrl+T = open a new tab
        Ctrl+W = close the tab
        Ctrl+Shift+T = open the last closed tab again
        Ctrl+Tab = go to the next tab
        Ctrl+Shift+Tab = go to the previous tab
        Ctrl+L = go to the address bar
        Ctrl+R = load the page again
        F5 = load the page again
        Ctrl+F5 = load the page again without the cache
        Ctrl+Shift+R = load the page again without the cache
        Ctrl+D = add the page to the bookmarks
        Ctrl+H = open the history
        Ctrl+J = open the downloads
        Ctrl+U = show the page's source
        Ctrl+= = make the page larger
        Ctrl+- = make the page smaller
        Ctrl+0 = show the page in its usual size
        Alt+Left = go back
        Alt+Right = go forward
        F11 = fill the screen
        F12 = open the developer tools
        Ctrl+Shift+I = open the developer tools
        """;

    private const string ClassicIde = """
        Ctrl+K, Ctrl+C = comment the selection
        Ctrl+K, Ctrl+U = take the comment off the selection
        Ctrl+K, Ctrl+D = format the document
        Ctrl+K, Ctrl+F = format the selection
        Ctrl+K, Ctrl+X = insert a snippet
        Ctrl+K, Ctrl+S = surround the selection
        Ctrl+K, Ctrl+K = set or clear a bookmark
        Ctrl+K, Ctrl+N = go to the next bookmark
        Ctrl+K, Ctrl+P = go to the previous bookmark
        Ctrl+K, Ctrl+I = show quick information
        Ctrl+K, Ctrl+T = show the call hierarchy
        Ctrl+M, Ctrl+M = fold or unfold the block
        Ctrl+M, Ctrl+O = fold everything
        Ctrl+M, Ctrl+L = fold or unfold everything
        Ctrl+R, Ctrl+R = rename
        Ctrl+R, Ctrl+M = make a method of the selection
        Ctrl+R, Ctrl+G = tidy the usings
        Ctrl+R, Ctrl+T = debug the test
        Ctrl+R, T = run the test
        Ctrl+R, A = run all tests
        Ctrl+. = show quick actions
        Ctrl+Space = show suggestions
        Ctrl+Shift+Space = show the parameters
        Ctrl+T = search the code
        Ctrl+, = search the code
        Ctrl+; = search the files of the solution
        Ctrl+G = go to a line
        Ctrl+D = copy the line below
        Ctrl+L = cut the line
        Ctrl+H = replace
        Ctrl+Shift+F = search in all files
        Ctrl+Shift+H = replace in all files
        Ctrl+Shift+S = save everything
        Ctrl+Shift+B = build the solution
        Ctrl+- = go back
        Ctrl+Shift+- = go forward
        Ctrl+Alt+L = show the files of the solution
        Alt+Up = move the line up
        Alt+Down = move the line down
        F5 = start debugging
        Ctrl+F5 = start without debugging
        Shift+F5 = stop debugging
        Ctrl+Shift+F5 = start debugging again
        F9 = set or clear a breakpoint
        F10 = step over
        F11 = step into
        Shift+F11 = step out
        Ctrl+F10 = run to the cursor
        F12 = go to the definition
        Shift+F12 = find all references
        Ctrl+F12 = go to the implementation
        Alt+F12 = look at the definition here
        """;

    private const string CodeEditor = """
        Ctrl+K, Ctrl+C = comment the selection
        Ctrl+K, Ctrl+U = take the comment off the selection
        Ctrl+K, Ctrl+F = format the selection
        Ctrl+K, Ctrl+S = open the keyboard shortcuts
        Ctrl+K, Ctrl+T = choose a colour theme
        Ctrl+K, Ctrl+0 = fold everything
        Ctrl+K, Ctrl+J = unfold everything
        Ctrl+K, Ctrl+O = open a folder
        Ctrl+K, S = save everything
        Ctrl+K, V = show the preview at the side
        Ctrl+K, Z = show only the editor
        Ctrl+K, F = close the folder
        Ctrl+K, W = close all editors
        Ctrl+/ = turn the comment on or off
        Alt+Shift+A = turn the block comment on or off
        Alt+Shift+F = format the document
        Alt+Shift+O = tidy the imports
        Ctrl+P = go to a file
        Ctrl+Shift+P = find a command
        F1 = find a command
        Ctrl+Shift+O = go to a symbol
        Ctrl+T = search the code
        Ctrl+G = go to a line
        Ctrl+D = select the next one like it
        Ctrl+Shift+L = select all like it
        Ctrl+L = select the line
        Ctrl+Shift+K = delete the line
        Ctrl+Enter = add a line below
        Ctrl+Shift+Enter = add a line above
        Alt+Up = move the line up
        Alt+Down = move the line down
        Alt+Shift+Up = copy the line up
        Alt+Shift+Down = copy the line down
        Ctrl+Alt+Up = add a cursor above
        Ctrl+Alt+Down = add a cursor below
        Alt+Z = wrap long lines or not
        Ctrl+H = replace
        Ctrl+Shift+F = search in all files
        Ctrl+Shift+H = replace in all files
        Ctrl+Space = show suggestions
        Ctrl+Shift+Space = show the parameters
        Ctrl+. = show quick fixes
        Ctrl+` = show or hide the terminal
        Ctrl+Shift+` = open a new terminal
        Ctrl+B = show or hide the side bar
        Ctrl+J = show or hide the panel
        Ctrl+\ = split the editor
        Ctrl+, = open the settings
        Ctrl+Shift+E = show the files
        Ctrl+Shift+G = show source control
        Ctrl+Shift+D = show run and debug
        Ctrl+Shift+X = show the extensions
        Ctrl+Shift+M = show the problems
        Ctrl+Shift+V = show the preview
        Ctrl+Shift+B = build
        Ctrl+Shift+[ = fold the block
        Ctrl+Shift+] = unfold the block
        Ctrl+W = close the editor
        Ctrl+Tab = go to another editor
        Alt+Left = go back
        Alt+Right = go forward
        F2 = rename
        F5 = start debugging
        Ctrl+F5 = start without debugging
        Shift+F5 = stop debugging
        Ctrl+Shift+F5 = start debugging again
        F9 = set or clear a breakpoint
        F10 = step over
        F11 = step into
        Shift+F11 = step out
        F12 = go to the definition
        Shift+F12 = find all references
        Ctrl+F12 = go to the implementation
        Alt+F12 = look at the definition here
        """;

    private const string ActionIde = """
        Ctrl+/ = turn the comment on or off
        Ctrl+Shift+/ = turn the block comment on or off
        Ctrl+Alt+L = format the code
        Ctrl+Alt+O = tidy the imports
        Ctrl+N = find a class
        Ctrl+Shift+N = find a file
        Ctrl+Shift+A = find a command
        Ctrl+E = show recent files
        Ctrl+G = go to a line
        Ctrl+B = go to the declaration
        Ctrl+Alt+B = go to the implementation
        Ctrl+F12 = show the parts of the file
        Alt+F7 = find all uses
        Shift+F6 = rename
        Ctrl+Alt+M = make a method of the selection
        Ctrl+Alt+V = make a variable of the selection
        Ctrl+Alt+F = make a field of the selection
        Ctrl+Alt+N = put the variable's value in its place
        Ctrl+Alt+T = surround the selection
        Alt+Enter = show quick fixes
        Alt+Insert = write code for me
        Ctrl+Space = show suggestions
        Ctrl+P = show the parameters
        Ctrl+Q = show the documentation
        Ctrl+O = replace a method of the base class
        Ctrl+I = write the methods of the interface
        Ctrl+D = copy the line below
        Ctrl+Y = delete the line
        Ctrl+W = select more
        Ctrl+Shift+W = select less
        Ctrl+Shift+Up = move the lines up
        Ctrl+Shift+Down = move the lines down
        Ctrl+Shift+Enter = finish the statement
        Ctrl+R = replace
        Ctrl+Shift+F = search in all files
        Ctrl+Shift+R = replace in all files
        Ctrl+Alt+Left = go back
        Ctrl+Alt+Right = go forward
        Ctrl+Alt+S = open the settings
        Ctrl+F9 = build the project
        Shift+F10 = run
        Shift+F9 = debug
        Ctrl+F2 = stop the program
        Ctrl+F8 = set or clear a breakpoint
        F8 = step over
        F7 = step into
        Shift+F8 = step out
        F9 = let the program go on
        F2 = go to the next problem
        Ctrl+K = commit
        Ctrl+Shift+K = push
        Ctrl+T = bring the project up to date
        Alt+F12 = show or hide the terminal
        """;

    private const string Terminal = """
        Ctrl+Shift+C = copy
        Ctrl+Shift+V = paste
        """;

    private const string Letters = """
        Ctrl+B = make it bold
        Ctrl+I = make it italic
        Ctrl+U = underline it
        Ctrl+K = put in a link
        Ctrl+H = replace
        """;

    private const string Tables = """
        F2 = change the cell
        Ctrl+; = put in today's date
        Ctrl+Shift+L = turn the filters on or off
        Ctrl+1 = format the cells
        Ctrl+T = make a table
        """;

    private const string Slides = """
        F5 = start the slide show
        Shift+F5 = start the slide show from here
        Ctrl+M = add a slide
        """;

    /// <summary>The sets a kind of program uses, the closest first.</summary>
    private static string[] SetsOf(ProgramKind kind) => kind switch
    {
        ProgramKind.Browser => new[] { Browser, Usual, Windows },
        ProgramKind.ClassicIde => new[] { ClassicIde, Redo, Usual, Windows },
        ProgramKind.CodeEditor => new[] { CodeEditor, Redo, Usual, Windows },
        ProgramKind.ActionIde => new[] { ActionIde, Usual, Windows },
        ProgramKind.Terminal => new[] { Terminal, Windows },
        ProgramKind.Files => new[] { Files, Redo, Usual, Windows },
        ProgramKind.Writing => new[] { Letters, Redo, Usual, Windows },
        ProgramKind.Tables => new[] { Tables, Letters, Redo, Usual, Windows },
        ProgramKind.Slides => new[] { Slides, Letters, Redo, Usual, Windows },
        _ => new[] { Usual, Windows },
    };

    /// <summary>
    /// Whether the programs of a kind take a sign's shortcut from the key's place: Ctrl+/ of a US keyboard is Ctrl+# on a German one.
    /// The others go by the sign itself, or have other keys in other languages.
    /// </summary>
    internal static bool TakesPlaces(ProgramKind kind) => kind is ProgramKind.ClassicIde or ProgramKind.CodeEditor;

    private static readonly string[] Held = { "WIN", "CTRL", "ALT", "SHIFT" };

    /// <summary>The lines of a kind's sets as they are written here, for the tests.</summary>
    internal static IEnumerable<(string Keys, string Does)> Written(ProgramKind kind) => SetsOf(kind).SelectMany(Lines);

    private static readonly Dictionary<ProgramKind, IReadOnlyDictionary<string, string>> All =
        Enum.GetValues<ProgramKind>().ToDictionary(k => k, k =>
        {
            var all = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (keys, does) in Written(k)) all.TryAdd(Same(keys), does);
            return (IReadOnlyDictionary<string, string>)all;
        });

    internal static IEnumerable<(string Keys, string Does)> Lines(string set)
    {
        foreach (var line in set.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            int at = line.LastIndexOf(" = ", StringComparison.Ordinal);
            yield return (line[..at], line[(at + 3)..]);
        }
    }

    /// <summary>The shortcuts known for a kind of program: the keys, written one way, and what they do.</summary>
    public static IReadOnlyDictionary<string, string> For(ProgramKind kind) => All[kind];

    /// <summary>What the best known keys do. Guides in other languages say these; the names of rarer ones are left out there.</summary>
    public static IReadOnlyList<string> InEveryLanguage { get; } = new[]
    {
        N("open the Start menu"), N("show the desktop"), N("open the file manager"), N("open the system's settings"), N("lock the computer"), N("open the Run box"), N("search"),
        N("open the clipboard history"), N("choose an emoji"), N("see all open windows"), N("make the window fill the screen"), N("put the window on the left half"),
        N("put the window on the right half"), N("take a picture of part of the screen"), N("save a picture of the screen"), N("take a picture of the screen"), N("switch to another window"),
        N("close the window"), N("open the task manager"),
        N("select everything"), N("copy"), N("cut"), N("paste"), N("undo"), N("redo"), N("save"), N("open something"), N("start a new one"), N("print"), N("find something"), N("go to the start"),
        N("go to the end"), N("open the help"),
        N("give it a new name"), N("show the folder again"), N("make a new folder"), N("go to the folder above"), N("go back"), N("go forward"), N("show its properties"), N("go to the address bar"),
        N("delete it"), N("delete it for good"),
        N("open a new window"), N("open a new tab"), N("close the tab"), N("open the last closed tab again"), N("go to the next tab"), N("go to the previous tab"), N("load the page again"),
        N("load the page again without the cache"), N("add the page to the bookmarks"), N("open the history"), N("open the downloads"), N("show the page's source"), N("make the page larger"),
        N("make the page smaller"), N("show the page in its usual size"), N("fill the screen"), N("open the developer tools"),
        N("replace"), N("save everything"), N("go to a line"),
    };

    private static readonly Lazy<HashSet<string>> _ours = new(() => Enum.GetValues<ProgramKind>().SelectMany(k => For(k).Values).ToHashSet(StringComparer.Ordinal));

    /// <summary>Whether ClickTrail itself says this for some keys, so that the words are not a name that somebody gave them.</summary>
    internal static bool IsOurs(string does) => _ours.Value.Contains(does);

    /// <summary>What keys do as words of their own under them: "Comment the selection". At most 40 letters, as a video shows.</summary>
    public static string? Caption(string? does)
    {
        if (does?.Trim() is not { Length: > 0 } text) return null;
        text = char.ToUpperInvariant(text[0]) + text[1..];
        return text.Length <= 40 ? text : text[..39].TrimEnd() + "…";
    }

    /// <summary>The name that stands under the keys in a video: the author's own, or the known one of the program it names.</summary>
    public static string? Under(Overlay keys) => keys.Command is { } own ? own.Length == 0 ? null : own : keys.Program is { } program ? Caption(Of(program, keys.Text)) : null;

    /// <summary>What keys do in a program, or null when they are not known.</summary>
    public static string? Of(string? program, string? keys) => keys is { Length: > 0 } && For(KindOf(program)).TryGetValue(Same(keys), out var does) ? does : null;

    /// <summary>
    /// Keys written one way, so that "shift + Alt+a" and "Alt+Shift+A" are the same: capitals, no spaces, and the keys that
    /// are held in a fixed order. Groups of a sequence stay apart ("CTRL+K, CTRL+C").
    /// </summary>
    public static string Same(string keys) => string.Join(", ", KeyStrokes.Groups(keys).Select(g =>
    {
        var names = g.Select(Name).ToList();
        return string.Join("+", names.Where(Held.Contains).OrderBy(n => Array.IndexOf(Held, n)).Concat(names.Where(n => !Held.Contains(n))));
    }));

    /// <summary>Whether each group has a key besides the ones that are only held (Ctrl alone is no shortcut; the Windows key is).</summary>
    public static bool CanBePressed(string keys) => Same(keys) is { Length: > 0 } same && same.Split(", ").All(g => g == "WIN" || g.Split('+').Any(k => !Held.Contains(k)));

    private static string Name(string key) => key.Trim().ToUpperInvariant() switch
    {
        "CONTROL" => "CTRL",
        "WINDOWS" or "META" or "SUPER" => "WIN",
        "OPTION" => "ALT",
        "PLUS" => "=",
        "COMMA" => ",",
        "MINUS" => "-",
        "ESCAPE" => "ESC",
        "RETURN" => "ENTER",
        "DEL" => "DELETE",
        "INS" => "INSERT",
        "PGUP" or "PAGEUP" => "PAGE UP",
        "PGDN" or "PAGEDOWN" => "PAGE DOWN",
        "PRTSC" or "PRINTSCREEN" => "PRINT SCREEN",
        var name => KeysElsewhere.Known(name) ?? name,
    };
}
