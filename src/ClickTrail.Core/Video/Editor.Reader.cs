namespace ClickTrail.Core.Video;

/// <summary>A file as the reader sees it: its name, its language and its lines.</summary>
public readonly record struct CodeText(string Name, string? Language, IReadOnlyList<string> Lines);

/// <summary>A method (or a function) found in code. Lines are counted from 1.</summary>
/// <param name="From">The line its declaration starts on.</param>
/// <param name="Body">The line its body starts on.</param>
public sealed record CodeMethod(string Name, string? Class, int File, int From, int Body, int To)
{
    /// <summary>"Order.Total", or only the name of a function outside a class.</summary>
    public string Full => Class is null ? Name : Class + "." + Name;
    /// <summary>Where its name stands: the line (from 1) and the letter (from 0).</summary>
    internal (int Line, int Letter) Named { get; init; }

    /// <summary>Its code from its name on, as one line: the names it takes, and its body.</summary>
    internal string Whole(IReadOnlyList<string> lines) =>
        string.Join(' ', Enumerable.Range(Named.Line, To - Named.Line + 1).Select(n => (n == Named.Line ? lines[n - 1][Named.Letter..] : lines[n - 1]).Trim()));
}

/// <summary>A class, an interface, a record or an enum found in code. Lines are counted from 1.</summary>
public sealed record CodeClass(string Name, string Kind, bool Abstract, int File, int From, int To, IReadOnlyList<string> Bases);

/// <summary>A place where one class names another or calls something of it: the file, the line (from 1) and the letters (from 0).</summary>
public readonly record struct CodePlace(int File, int Line, int Letter, int Length);

/// <summary>How one class depends on another: by what it is made from, and in how many places it uses it.</summary>
/// <param name="Style">Inherits, Implements, or Uses.</param>
public sealed record CodeUse(string From, string To, EdgeStyle Style, IReadOnlyList<CodePlace> Places)
{
    public int Count => Places.Count;
}

/// <summary>A piece of infrastructure a file asks for: what it is called, what kind it is, its lines, and which others it names.</summary>
public sealed record CodeResource(string Name, string Kind, int File, int From, int To, IReadOnlyList<string> Needs);

/// <summary>
/// Reads code well enough to draw it: its classes and methods, which class uses which and how often, which handler catches
/// an error, and which lines do something. It knows code written with braces (C#, Java, TypeScript and their like) and code
/// written by indentation (Python), and the blocks of infrastructure files. It is no compiler: a name is the class of that
/// name wherever it is written.
/// </summary>
public sealed class CodeReader
{
    internal readonly record struct Token(string Text, int Line, int Letter, bool Word)
    {
        public int End => Letter + Text.Length;
    }

    private readonly IReadOnlyList<CodeText> _files;
    private readonly List<List<Token>> _tokens = new();
    private readonly List<CodeClass> _classes = new();
    private readonly List<CodeMethod> _methods = new();
    private readonly List<(int File, int From, int To, int Catch, IReadOnlyList<string> Types)> _tries = new();
    private readonly List<CodeResource> _resources = new();
    private IReadOnlyList<CodeUse>? _uses;

    public CodeReader(IReadOnlyList<CodeText> files)
    {
        _files = files;
        for (int f = 0; f < files.Count; f++)
        {
            bool indented = Indented(files[f]);
            var tokens = Split(files[f].Lines, indented || Marked(files[f]));
            _tokens.Add(tokens);
            if (IsInfrastructure(files[f])) { Resources(f, tokens); continue; }
            if (indented) ByIndentation(f, tokens); else ByBraces(f, tokens);
        }
    }

    public IReadOnlyList<CodeClass> Classes => _classes;
    public IReadOnlyList<CodeMethod> Methods => _methods;
    public IReadOnlyList<CodeResource> Infrastructure => _resources;
    public IReadOnlyList<CodeUse> Uses => _uses ??= FindUses();

    // ------------------------------------------------------------------ languages

    /// <summary>The language of a file: as given, else from its name's ending.</summary>
    public static string? LanguageOf(string? name, string? given)
    {
        if (!string.IsNullOrWhiteSpace(given)) return given;
        string ending = name is null ? "" : name[(name.LastIndexOf('.') + 1)..].ToLowerInvariant();
        return ending switch
        {
            "cs" => "csharp", "java" => "java", "ts" or "tsx" => "typescript", "js" or "jsx" => "javascript", "py" => "python", "sql" => "sql",
            "yml" or "yaml" => "yaml", "tf" or "hcl" => "hcl", "json" => "json", "go" => "go", "rs" => "rust", "kt" => "kotlin", "cpp" or "h" or "hpp" or "cc" => "cpp",
            "txt" or "log" => "text", _ => null,
        };
    }

    private static string Language(CodeText f) => (LanguageOf(f.Name, f.Language) ?? "").Trim().ToLowerInvariant();
    private static bool Indented(CodeText f) => Language(f) is "python" or "py";
    /// <summary>A # starts a comment.</summary>
    private static bool Marked(CodeText f) => Language(f) is "yaml" or "yml" or "hcl" or "terraform" or "ruby" or "shell" or "bash";
    public static bool IsInfrastructure(CodeText f) =>
        Language(f) is "hcl" or "terraform" or "bicep" or "yaml" or "yml";

    /// <summary>The words and signs of one line of a file. In a file that describes servers, a word in quotes names something, too.</summary>
    internal static IEnumerable<Token> NamesIn(CodeText f, string line)
    {
        bool blocks = IsInfrastructure(f);
        foreach (var t in Split(new[] { line }, Indented(f) || Marked(f)))
            yield return blocks && t.Text.Length > 3 && t.Text[0] is '"' or '\'' && t.Text[1..^1].All(c => char.IsLetterOrDigit(c) || c is '_' or '-')
                ? new Token(t.Text[1..^1], t.Line, t.Letter + 1, true) : t;
    }

    // ------------------------------------------------------------------ tokens

    /// <summary>The words and signs of code, without its comments and with each text in quotes as one.</summary>
    internal static List<Token> Split(IReadOnlyList<string> lines, bool hash)
    {
        var made = new List<Token>();
        bool block = false;
        string? longText = null;
        for (int l = 0; l < lines.Count; l++)
        {
            string s = lines[l];
            int i = 0;
            while (i < s.Length)
            {
                if (longText is not null)
                {
                    int end = s.IndexOf(longText, i, StringComparison.Ordinal);
                    if (end < 0) break;
                    i = end + longText.Length;
                    longText = null;
                    continue;
                }
                if (block)
                {
                    int end = s.IndexOf("*/", i, StringComparison.Ordinal);
                    if (end < 0) break;
                    (block, i) = (false, end + 2);
                    continue;
                }
                char c = s[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (!hash && c == '/' && i + 1 < s.Length && s[i + 1] == '/') break;
                if (hash && c == '#') break;
                if (!hash && c == '/' && i + 1 < s.Length && s[i + 1] == '*') { block = true; i += 2; continue; }
                if (c is '"' or '\'' or '`')
                {
                    string three = new(c, 3);
                    if (c != '`' && string.CompareOrdinal(s, i, three, 0, 3) == 0)
                    {
                        made.Add(new Token("\"", l + 1, i, false));
                        (longText, i) = (three, i + 3);
                        continue;
                    }
                    int j = i + 1;
                    while (j < s.Length && s[j] != c) j += s[j] == '\\' ? 2 : 1;
                    j = Math.Min(s.Length, j + 1);
                    made.Add(new Token(s[i..j], l + 1, i, false));
                    i = j;
                    continue;
                }
                if (char.IsLetter(c) || c == '_' || c == '@' && i + 1 < s.Length && (char.IsLetter(s[i + 1]) || s[i + 1] == '_'))
                {
                    int j = i + 1;
                    while (j < s.Length && (char.IsLetterOrDigit(s[j]) || s[j] == '_')) j++;
                    made.Add(new Token(s[i..j], l + 1, i, c != '@'));
                    i = j;
                    continue;
                }
                if (char.IsDigit(c))
                {
                    int j = i + 1;
                    while (j < s.Length && (char.IsLetterOrDigit(s[j]) || s[j] is '_' or '.' && j + 1 < s.Length && char.IsDigit(s[j + 1]))) j++;
                    made.Add(new Token(s[i..j], l + 1, i, false));
                    i = j;
                    continue;
                }
                if (i + 1 < s.Length && s.Substring(i, 2) is "=>" or "->" or "::" or "==" or "!=" or "<=" or ">=" or "&&" or "||" or "??" or "+=" or "-=" or "?.")
                {
                    made.Add(new Token(s.Substring(i, 2), l + 1, i, false));
                    i += 2;
                    continue;
                }
                made.Add(new Token(c.ToString(), l + 1, i, false));
                i++;
            }
        }
        return made;
    }

    private static readonly HashSet<string> ClassWords = new(StringComparer.Ordinal) { "class", "interface", "record", "struct", "enum", "trait" };

    /// <summary>Words that look like a call but are none, and words that are never a method's name.</summary>
    private static readonly HashSet<string> NotMethods = new(StringComparer.Ordinal)
    {
        "if", "for", "foreach", "while", "switch", "catch", "using", "lock", "return", "new", "throw", "await", "typeof", "nameof", "sizeof", "default",
        "do", "else", "try", "finally", "when", "in", "is", "as", "and", "or", "not", "super", "this", "base", "yield", "case", "function",
    };

    private static readonly HashSet<string> Before = new(StringComparer.Ordinal)
    {
        "public", "private", "protected", "internal", "static", "async", "abstract", "virtual", "override", "sealed", "final", "synchronized", "extern", "partial", "readonly",
        "get", "set", "export", "default", "function", "void", "const",
    };

    // ------------------------------------------------------------------ code with braces

    /// <summary>The place of the sign that closes the one at <paramref name="at"/>; the last token when none does.</summary>
    private static int Close(List<Token> t, int at)
    {
        string open = t[at].Text, close = open switch { "{" => "}", "(" => ")", "[" => "]", _ => ">" };
        int deep = 0;
        for (int i = at; i < t.Count; i++)
        {
            if (t[i].Text == open) deep++;
            else if (t[i].Text == close && --deep == 0) return i;
        }
        return t.Count - 1;
    }

    private void ByBraces(int file, List<Token> t)
    {
        // Each class with where its body is, so that what is found inside is given to the innermost one.
        var bodies = new List<(string Name, int From, int To)>();
        for (int i = 0; i + 1 < t.Count; i++)
        {
            if (!t[i].Word || !ClassWords.Contains(t[i].Text)) continue;
            int n = i + 1;
            if (t[i].Text == "record" && t[n].Text is "struct" or "class") n++;
            if (n >= t.Count || !t[n].Word || ClassWords.Contains(t[n].Text) || i > 0 && t[i - 1].Text is "." or "(" or ":" or ",") continue;
            string name = t[n].Text;
            var bases = new List<string>();
            bool after = false, where = false;
            int k = n + 1;
            for (; k < t.Count && t[k].Text is not ("{" or ";"); k++)
            {
                if (t[k].Text is "(" or "<" or "[") { k = Close(t, k); continue; }
                if (t[k].Text == "where") where = true;
                if (where) continue;
                if (t[k].Text is ":" or "extends" or "implements" or "with") { after = true; continue; }
                if (after && t[k].Word && (k + 1 >= t.Count || t[k + 1].Text is not ("." or "::"))) bases.Add(t[k].Text);
            }
            bool isAbstract = false;
            int first = i;
            for (int b = i - 1; b >= 0 && t[b].Word && Before.Contains(t[b].Text); b--) { isAbstract |= t[b].Text == "abstract"; first = b; }
            int end = k >= t.Count ? t.Count - 1 : t[k].Text == "{" ? Close(t, k) : k;
            _classes.Add(new CodeClass(name, t[i].Text, isAbstract, file, t[first].Line, t[end].Line, bases));
            if (k < t.Count && t[k].Text == "{") bodies.Add((name, k, end));
        }
        // Which open bracket each token stands in, so that a class's own parts are told from what is inside its methods.
        var within = new int[t.Count];
        var opened = new Stack<int>();
        for (int i = 0; i < t.Count; i++)
        {
            if (t[i].Text == "}" && opened.Count > 0) opened.Pop();
            within[i] = opened.Count > 0 ? opened.Peek() : -1;
            if (t[i].Text == "{") opened.Push(i);
        }
        // Methods: a name and a list in brackets that is followed by a body, where a statement can start; and what a class
        // works out when it is asked ("decimal Total => price * count;").
        int skip = -1;
        for (int i = 1; i + 1 < t.Count; i++)
        {
            if (i <= skip || !t[i].Word || t[i + 1].Text is not ("(" or "<" or "=>" or "{" or "=") || NotMethods.Contains(t[i].Text) || ClassWords.Contains(t[i].Text)) continue;
            var before = t[i - 1];
            string? inside = bodies.Where(b => b.From < i && i < b.To).OrderByDescending(b => b.From).Select(b => b.Name).FirstOrDefault();
            bool own = bodies.Any(b => b.From == within[i]);
            // const total = (items) => …
            int named = -1;
            if (t[i + 1].Text == "=")
            {
                if (before.Text is not ("const" or "let" or "var") && !own) continue;
                named = i + 2;
                if (named < t.Count && t[named].Text == "async") named++;
                if (named >= t.Count) continue;
                named = t[named].Text == "(" ? Close(t, named) + 1 : t[named].Word ? named + 1 : t.Count;
                if (named < t.Count && t[named].Text == ":") while (named < t.Count && t[named].Text is not ("=>" or ";" or "{")) named++;
                if (named >= t.Count || t[named].Text != "=>") continue;
            }
            bool typed = before.Word && !NotMethods.Contains(before.Text) && !ClassWords.Contains(before.Text) && before.Text is not ("extends" or "implements" or "with") || before.Text is ">" or "]" or "?" or "*";
            int k = named > 0 ? named : i + 1;
            if (named > 0) { }
            else if (t[k].Text is "=>" or "{")
            {
                if (!own || !typed || t[k].Text == "{" && !Enumerable.Range(k, Close(t, k) - k).Any(j => t[j].Text is "get" or "set" or "init" && t[j + 1].Text is "{" or "=>")) continue;
            }
            else
            {
                int open = k;
                if (t[open].Text == "<") { open = Close(t, open) + 1; if (open >= t.Count || t[open].Text != "(") continue; }
                bool bare = inside is not null && (t[i].Text == inside || own && before.Text is "{" or "}" or ";") || before.Text == "function";
                if (!typed && !bare) continue;
                k = Close(t, open) + 1;
                // What may stand between the brackets and the body: a type, what it throws, a constraint, a call to the base.
                while (k < t.Count && t[k].Text is not ("{" or "=>" or ";" or "}" or "=" or ")"))
                    k = t[k].Text is "(" or "<" or "[" ? Close(t, k) + 1 : k + 1;
                if (k >= t.Count || t[k].Text is not ("{" or "=>" or ";")) continue;
                if (t[k].Text == ";" && !(own && typed)) continue;           // a call, or a line of code that ends here
            }
            // It starts after the statement or the bracket before it; "Item[]" is part of it, "[Test]" is not.
            int first = i;
            while (first > 0 && (t[first - 1].Text is not (";" or "}" or "{" or ")" or "]" or "=>") || first > 1 && t[first - 1].Text == "]" && t[first - 2].Text == "[")) first -= t[first - 1].Text == "]" ? 2 : 1;
            int end;
            if (named > 0 && k + 1 < t.Count && t[k + 1].Text == "{") k++;
            if (t[k].Text == "{") end = Close(t, k);
            else if (t[k].Text == ";") end = k;
            else
            {
                end = k;
                int deep = 0;
                for (; end < t.Count; end++)
                {
                    if (t[end].Text is "(" or "{" or "[") deep++;
                    else if (t[end].Text is ")" or "}" or "]") { if (--deep < 0) { end--; break; } }
                    else if (t[end].Text == ";" && deep == 0) break;
                }
                end = Math.Min(end, t.Count - 1);
            }
            _methods.Add(new CodeMethod(t[i].Text, inside, file, t[first].Line, t[k].Line, t[end].Line) { Named = (t[i].Line, t[i].Letter) });
            skip = k;
        }
        // Handlers: try { … } catch (Type name) { … }
        for (int i = 0; i + 1 < t.Count; i++)
        {
            if (t[i].Text != "try" || t[i + 1].Text != "{") continue;
            int end = Close(t, i + 1);
            for (int k = end + 1; k < t.Count && t[k].Text == "catch";)
            {
                var types = new List<string>();
                int body = k + 1;
                if (body < t.Count && t[body].Text == "(")
                {
                    int close = Close(t, body);
                    var held = t.GetRange(body + 1, Math.Max(0, close - body - 1));
                    var words = held.Where(x => x.Word && x.Text != "final").Select(x => x.Text).ToList();
                    // "catch (e)" in a script only names it; "catch (StockException e)", "catch (StockException)" and "catch (A | B e)" give types.
                    if (held.All(x => x.Text != ":") && (words.Count > 1 || words.Count == 1 && char.IsUpper(words[0][0]))) types.AddRange(words.Take(Math.Max(1, words.Count - 1)));
                    body = close + 1;
                }
                _tries.Add((file, t[i].Line, t[end].Line, t[k].Line, types));
                while (body < t.Count && t[body].Text != "{") body++;
                if (body >= t.Count) break;
                k = Close(t, body) + 1;
            }
        }
    }

    // ------------------------------------------------------------------ code by indentation

    internal static int Depth(string line)
    {
        int d = 0;
        foreach (char c in line) if (c == ' ') d++; else if (c == '\t') d += 4; else break;
        return d;
    }

    /// <summary>The last line of the block that a line opens: those after it that stand further in.</summary>
    private static int BlockEnd(IReadOnlyList<string> lines, int from)
    {
        int depth = Depth(lines[from - 1]), last = from;
        for (int l = from + 1; l <= lines.Count; l++)
        {
            if (string.IsNullOrWhiteSpace(lines[l - 1])) continue;
            if (Depth(lines[l - 1]) <= depth) break;
            last = l;
        }
        return last;
    }

    private void ByIndentation(int file, List<Token> t)
    {
        var lines = _files[file].Lines;
        for (int i = 0; i + 1 < t.Count; i++)
        {
            bool first = i == 0 || t[i - 1].Line != t[i].Line;
            if (t[i].Text == "class" && first && t[i + 1].Word)
            {
                var bases = new List<string>();
                if (i + 2 < t.Count && t[i + 2].Text == "(" && t[i + 2].Line == t[i].Line)
                    for (int k = i + 3, end = Close(t, i + 2); k < end; k++)
                        if (t[k].Word && (k + 1 >= t.Count || t[k + 1].Text is not ("." or "="))) bases.Add(t[k].Text);
                bool isAbstract = bases.Remove("ABC") | bases.Remove("Protocol");
                _classes.Add(new CodeClass(t[i + 1].Text, isAbstract ? "interface" : "class", isAbstract, file, t[i].Line, BlockEnd(lines, t[i].Line), bases.Where(b => b != "object").ToList()));
            }
            else if (t[i].Text == "def" && t[i + 1].Word)
            {
                int line = t[i].Line;
                string? inside = _classes.Where(c => c.File == file && c.From < line && line <= c.To).OrderByDescending(c => c.From).Select(c => c.Name).FirstOrDefault();
                _methods.Add(new CodeMethod(t[i + 1].Text, inside, file, line, line, BlockEnd(lines, line)) { Named = (t[i + 1].Line, t[i + 1].Letter) });
            }
            else if (t[i].Text == "try" && first && t[i + 1].Text == ":")
            {
                int from = t[i].Line, to = BlockEnd(lines, from), depth = Depth(lines[from - 1]);
                for (int l = to + 1; l <= lines.Count; l++)
                {
                    if (string.IsNullOrWhiteSpace(lines[l - 1])) continue;
                    if (Depth(lines[l - 1]) != depth || !lines[l - 1].TrimStart().StartsWith("except", StringComparison.Ordinal)) break;
                    var types = t.Where(x => x.Line == l && x.Word && x.Text is not ("except" or "as")).Select(x => x.Text).ToList();
                    int named = t.FindIndex(x => x.Line == l && x.Text == "as");
                    if (named >= 0 && types.Count > 0) types.RemoveAt(types.Count - 1);
                    _tries.Add((file, from, to, l, types));
                    l = BlockEnd(lines, l);
                }
            }
        }
    }

    // ------------------------------------------------------------------ who uses whom

    private IReadOnlyList<CodeUse> FindUses()
    {
        var made = new List<CodeUse>();
        var byName = new Dictionary<string, CodeClass>(StringComparer.Ordinal);
        foreach (var c in _classes) byName.TryAdd(c.Name, c);
        foreach (var a in _classes)
        {
            foreach (var b in a.Bases)
            {
                if (!byName.TryGetValue(b, out var parent) || parent == a) continue;
                var place = _tokens[a.File].Where(t => t.Line >= a.From && t.Text == b).Select(t => new CodePlace(a.File, t.Line, t.Letter, t.Text.Length)).Take(1).ToList();
                made.Add(new CodeUse(a.Name, b, parent.Kind == "interface" && a.Kind != "interface" ? EdgeStyle.Implements : EdgeStyle.Inherits, place));
            }
            var tokens = _tokens[a.File].Where(t => t.Line >= a.From && t.Line <= a.To).ToList();
            bool indented = Indented(_files[a.File]);
            int body = tokens.FindIndex(t => indented ? t.Text == ":" : t.Text is "{" or ";") + 1, start = body, shut = body;
            // A class with its parts in brackets ("class Order(Discount d)") uses them too; what it is made from is no use.
            int named = tokens.FindIndex(t => t.Text == a.Name);
            if (named >= 0 && named + 1 < tokens.Count && tokens[named + 1].Text == "(" && !indented)
            {
                body = named + 1;
                int depth = 0;
                for (shut = body; shut < tokens.Count; shut++)
                    if (tokens[shut].Text == "(") depth++;
                    else if (tokens[shut].Text == ")" && --depth == 0) break;
                start = Math.Max(shut, tokens.FindIndex(Math.Min(shut, tokens.Count - 1), t => t.Text is "{" or ";"));
            }
            // Lines of a class inside this one are that class's own.
            bool Own(Token t) => !_classes.Any(c => c != a && c.File == a.File && c.From > a.From && c.To <= a.To && t.Line >= c.From && t.Line <= c.To);
            bool Made(int i) => i > shut && i < start;
            var typeOf = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = Math.Max(0, body); i < tokens.Count; i++)
            {
                if (!Own(tokens[i]) || !tokens[i].Word) continue;
                string at = tokens[i].Text;
                if (byName.ContainsKey(at) && at != a.Name)
                {
                    // Discount discount; Discount? d = …
                    int n = i + 1 < tokens.Count && tokens[i + 1].Text == "?" ? i + 2 : i + 1;
                    if (n < tokens.Count && tokens[n].Word && tokens[n].Line == tokens[i].Line && (n + 1 >= tokens.Count || tokens[n + 1].Text is ";" or "=" or "," or ")" or "{" or "in" or "=>" or ":"))
                        typeOf[tokens[n].Text] = at;
                    // discount: Discount (but "items: Item[]" is a list, not an Item)
                    if (i > 1 && tokens[i - 1].Text == ":" && tokens[i - 2].Word && (i + 1 >= tokens.Count || tokens[i + 1].Text != "[")) typeOf[tokens[i - 2].Text] = at;
                    // discount = new Discount(…), discount = Discount(…)
                    int e = i - 1;
                    if (e >= 0 && tokens[e].Text == "new") e--;
                    if (e > 0 && tokens[e].Text == "=" && tokens[e - 1].Word && i + 1 < tokens.Count && tokens[i + 1].Text == "(") typeOf[tokens[e - 1].Text] = at;
                }
            }
            var places = new Dictionary<string, List<CodePlace>>(StringComparer.Ordinal);
            for (int i = Math.Max(0, body); i < tokens.Count; i++)
            {
                if (Made(i) || !Own(tokens[i]) || !tokens[i].Word) continue;
                string at = tokens[i].Text;
                // "public Printer Printer { get; }": the second one is only the property's name.
                if (i > 0 && byName.ContainsKey(at) && (tokens[i - 1].Text == at || i > 1 && tokens[i - 1].Text == "?" && tokens[i - 2].Text == at)) continue;
                string? other = byName.ContainsKey(at) && at != a.Name ? at
                    : typeOf.TryGetValue(at, out var type) && i + 1 < tokens.Count && tokens[i + 1].Text is "." or "?." && !(i > 0 && tokens[i - 1].Text == "." && tokens[Math.Max(0, i - 2)].Text is not ("this" or "self")) ? typeOf[at]
                    : null;
                if (other is null) continue;
                if (!places.TryGetValue(other, out var list)) places[other] = list = new();
                list.Add(new CodePlace(a.File, tokens[i].Line, tokens[i].Letter, tokens[i].Text.Length));
            }
            foreach (var (other, where) in places) made.Add(new CodeUse(a.Name, other, EdgeStyle.Uses, where));
        }
        return made;
    }

    // ------------------------------------------------------------------ questions about a line

    /// <summary>The innermost method a line is in.</summary>
    public CodeMethod? MethodAt(int file, int line) => _methods.Where(m => m.File == file && m.From <= line && line <= m.To).OrderByDescending(m => m.From).FirstOrDefault();

    /// <summary>The innermost class a line is in.</summary>
    public CodeClass? ClassAt(int file, int line) => _classes.Where(c => c.File == file && c.From <= line && line <= c.To).OrderByDescending(c => c.From).FirstOrDefault();

    /// <summary>What the errors of the languages' own libraries are made from; those of the code itself are read from it.</summary>
    private static readonly Dictionary<string, string> MadeFrom = (
        "ArgumentException: ArgumentNullException ArgumentOutOfRangeException; ArithmeticException: DivideByZeroException OverflowException; InvalidOperationException: ObjectDisposedException; IOException: FileNotFoundException DirectoryNotFoundException; " +
        "RuntimeException: IllegalArgumentException IllegalStateException NullPointerException IndexOutOfBoundsException ClassCastException UnsupportedOperationException; IllegalArgumentException: NumberFormatException; " +
        "IndexOutOfBoundsException: ArrayIndexOutOfBoundsException StringIndexOutOfBoundsException; ArithmeticError: ZeroDivisionError OverflowError; LookupError: KeyError IndexError; ImportError: ModuleNotFoundError; " +
        "OSError: FileNotFoundError PermissionError TimeoutError ConnectionError; ValueError: UnicodeDecodeError UnicodeEncodeError; RuntimeError: NotImplementedError RecursionError").Split("; ")
        .SelectMany(x => x.Split(": ")[1].Split(' ').Select(child => (child, x.Split(": ")[0]))).ToDictionary(x => x.child, x => x.Item2, StringComparer.Ordinal);

    /// <summary>Errors that a Java method has to say it throws: a handler of RuntimeException does not take them.</summary>
    private static readonly HashSet<string> Checked = new(StringComparer.Ordinal) { "Exception", "IOException", "FileNotFoundException", "SQLException", "InterruptedException", "ClassNotFoundException", "TimeoutException", "ParseException", "URISyntaxException" };

    /// <summary>
    /// The line of the handler that catches an error raised on a line (in the method the line is in), or null when it goes on
    /// to the caller. An error that names its type ("StockException: none left") is caught by a handler of that type, of a
    /// type it is made from (in the code, or as the language has it), or of every type.
    /// </summary>
    public int? CatchFor(int file, int line, string? error = null)
    {
        var method = MethodAt(file, line);
        string? type = error is null ? null : new string(error.TakeWhile(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
        if (type is { Length: > 0 } && !(char.IsUpper(type[0]) && (type.EndsWith("Exception", StringComparison.Ordinal) || type.EndsWith("Error", StringComparison.Ordinal) || _classes.Any(c => c.Name == type)))) type = null;
        bool java = Language(_files[file]) is "java" or "kotlin", written = _classes.Any(c => c.Name == type);
        bool Takes(IReadOnlyList<string> types)
        {
            if (types.Count == 0 || type is null || types.Any(t => t is "Throwable" or "BaseException")) return true;
            // In Java an Error is no Exception; elsewhere Exception takes everything but a wish to stop.
            if (types.Contains("Exception") && !(java && type.EndsWith("Error", StringComparison.Ordinal)) && type is not ("KeyboardInterrupt" or "SystemExit")) return true;
            if (java && types.Contains("Error") && type.EndsWith("Error", StringComparison.Ordinal)) return true;
            // An error of the lesson's own that is not in the code shown is most likely one that need not be declared.
            if (java && types.Contains("RuntimeException") && !written && !Checked.Contains(type) && !type.EndsWith("Error", StringComparison.Ordinal)) return true;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var waiting = new Queue<string>(new[] { type });
            while (waiting.Count > 0)
            {
                var one = waiting.Dequeue();
                if (!seen.Add(one)) continue;
                if (types.Contains(one)) return true;
                foreach (var c in _classes.Where(c => c.Name == one)) foreach (var b in c.Bases) waiting.Enqueue(b);
                if (MadeFrom.TryGetValue(one, out var parent)) waiting.Enqueue(parent);
            }
            return false;
        }
        return _tries.Where(t => t.File == file && t.From <= line && line <= t.To && (method is null || t.From >= method.From && t.To <= method.To) && Takes(t.Types))
            .OrderByDescending(t => t.From).ThenBy(t => t.Catch).Select(t => (int?)t.Catch).FirstOrDefault();
    }

    private static readonly HashSet<string> Quiet = new(StringComparer.Ordinal) { "{", "}", "(", ")", ";", ",", "else", "try", "finally", "do", "[", "]", ":" };

    /// <summary>A line that does something when the program runs: not empty, not a comment, not only brackets, not a declaration.</summary>
    public bool Runs(int file, int line)
    {
        var tokens = _tokens[file].Where(t => t.Line == line).ToList();
        if (tokens.All(t => Quiet.Contains(t.Text)) || tokens[0].Text == "#") return false;
        // Outside every method: the statements of a script; not what a class or a file only declares.
        if (MethodAt(file, line) is not { } method)
            return ClassAt(file, line) is null && !tokens[0].Text.StartsWith('@') && tokens[0].Text is not ("using" or "import" or "package" or "namespace" or "from" or "[");
        if (line < method.Body) return false;
        if (line == method.Body)
        {
            // "public decimal Total() => price * count;" does its work on the line it is declared on; "{ return 1; }" too.
            int arrow = tokens.FindIndex(t => t.Text is "=>" or "{");
            return arrow >= 0 && tokens.Skip(arrow + 1).Any(t => !Quiet.Contains(t.Text) && t.Text is not ("get" or "set" or "init"));
        }
        return tokens[0].Text is not ("catch" or "except") && !(tokens[0].Text == "}" && tokens.Count > 1 && tokens[1].Text == "catch");
    }

    /// <summary>The names written on a line (not in quotes or comments), each with the letter it starts at.</summary>
    internal IEnumerable<(string Name, int Letter)> NamesOn(int file, int line) => _tokens[file].Where(t => t.Line == line && t.Word).Select(t => (t.Text, t.Letter));

    /// <summary>A line without code: blank, or only a comment.</summary>
    internal bool Empty(int file, int line) => _tokens[file].All(t => t.Line != line);

    internal bool Knows(int file, string name) => _tokens[file].Any(t => t.Text.TrimStart('@', '$') == name);
    internal IEnumerable<string> Names(int file) => _tokens[file].Where(t => t.Word && t.Text.Length > 1).Select(t => t.Text).Distinct();

    // ------------------------------------------------------------------ infrastructure

    private void Resources(int file, List<Token> t)
    {
        var lines = _files[file].Lines;
        string language = Language(_files[file]);
        var made = new List<(string Name, string Kind, int From, int To)>();
        static string Bare(string text) => text.Trim().Trim('"', '\'', '`').Trim();
        if (language is "yaml" or "yml")
        {
            // Services of a group ("services:" and what stands under it), or a document each with its "kind" and "name".
            int group = Enumerable.Range(1, lines.Count).FirstOrDefault(l => lines[l - 1].TrimEnd() is "services:" or "resources:");
            if (group > 0)
            {
                int? depth = null;
                for (int l = group + 1; l <= lines.Count; l++)
                {
                    string s = lines[l - 1];
                    if (string.IsNullOrWhiteSpace(s) || s.TrimStart().StartsWith('#')) continue;
                    int d = Depth(s);
                    if (d == 0) break;
                    depth ??= d;
                    if (d != depth || !s.TrimEnd().EndsWith(':')) continue;
                    int end = BlockEnd(lines, l);
                    string kind = Enumerable.Range(l + 1, Math.Max(0, end - l)).Select(k => lines[k - 1].Trim()).Where(x => x.StartsWith("image:", StringComparison.Ordinal) || x.StartsWith("type:", StringComparison.Ordinal))
                        .Select(x => Bare(x[(x.IndexOf(':') + 1)..])).FirstOrDefault() ?? "service";
                    made.Add((Bare(s.Trim().TrimEnd(':')), kind, l, end));
                }
            }
            else
            {
                int from = 1;
                for (int l = 1; l <= lines.Count + 1; l++)
                {
                    if (l <= lines.Count && lines[l - 1].Trim() != "---") continue;
                    string? kind = null, name = null;
                    for (int k = from; k < l; k++)
                    {
                        string s = lines[k - 1];
                        if (kind is null && s.StartsWith("kind:", StringComparison.Ordinal)) kind = Bare(s[5..]);
                        if (name is null && s.Trim().StartsWith("name:", StringComparison.Ordinal)) name = Bare(s.Trim()[5..]);
                    }
                    int to = l - 1;
                    while (to > from && string.IsNullOrWhiteSpace(lines[to - 1])) to--;
                    if (kind is not null && name is not null) made.Add((name, kind, from, to));
                    from = l + 1;
                }
            }
        }
        else
        {
            for (int i = 0; i + 2 < t.Count; i++)
            {
                if (i > 0 && t[i - 1].Line == t[i].Line || t[i].Text is not ("resource" or "module")) continue;
                int k = i + 1;
                var names = new List<string>();
                while (k < t.Count && t[k].Text is not ("{" or "=") && t[k].Line == t[i].Line) { if (t[k].Word || t[k].Text.StartsWith('"') || t[k].Text.StartsWith('\'')) names.Add(Bare(t[k].Text)); k++; }
                while (k < t.Count && t[k].Text != "{") k++;
                if (names.Count == 0 || k >= t.Count) continue;
                // resource "kind" "name" { … }, module "name" { … }, and resource name 'kind' = { … }
                bool quotedFirst = t[i + 1].Text[0] is '"' or '\'';
                string name = names.Count == 1 ? names[0] : quotedFirst ? names[1] : names[0], kind = names.Count == 1 ? t[i].Text : quotedFirst ? names[0] : names[1];
                made.Add((name, kind, t[i].Line, t[Close(t, k)].Line));
            }
        }
        foreach (var (name, kind, from, to) in made)
        {
            // It needs another when it names it in its own block: "network.shop.id", or only its name where that is how it is written.
            bool Names(string line, (string Name, string Kind, int From, int To) other) => language switch
            {
                "yaml" or "yml" => !NoNeed.Any(line.TrimStart('-', ' ').StartsWith) && HasName(line, other.Name),
                "bicep" => HasName(line, other.Name),
                _ => HasName(line, other.Kind + "." + other.Name),
            };
            var block = Enumerable.Range(from + 1, Math.Max(0, to - from)).Select(l => WithoutComment(t, lines, l)).ToList();
            var needs = made.Where(o => o.Name != name && block.Any(l => Names(l, o))).Select(o => o.Name).Distinct().ToList();
            _resources.Add(new CodeResource(name, kind, file, from, to, needs));
        }
    }

    /// <summary>What stands behind these is a name of something else.</summary>
    private static readonly string[] NoNeed = { "image:", "type:", "kind:", "name:" };

    private static string WithoutComment(List<Token> tokens, IReadOnlyList<string> lines, int line)
    {
        int end = tokens.Where(t => t.Line == line).Select(t => t.End).DefaultIfEmpty(0).Max();
        return lines[line - 1][..Math.Min(end, lines[line - 1].Length)];
    }

    /// <summary>A name that stands by itself: "shop" is not in "shop-pods".</summary>
    private static bool HasName(string text, string name)
    {
        static bool Part(char c) => char.IsLetterOrDigit(c) || c is '_' or '-';
        for (int i = text.IndexOf(name, StringComparison.Ordinal); i >= 0; i = text.IndexOf(name, i + 1, StringComparison.Ordinal))
            if ((i == 0 || !Part(text[i - 1])) && (i + name.Length >= text.Length || !Part(text[i + name.Length]))) return true;
        return false;
    }

    // ------------------------------------------------------------------ numbers of lines

    /// <summary>Lines written as "4", "4-6" or "1-3,7", in order and each once; null when it cannot be read.</summary>
    public static IReadOnlyList<int>? Lines(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var made = new SortedSet<int>();
        foreach (var part in text.Replace('–', '-').Split(',', StringSplitOptions.TrimEntries))
        {
            var ends = part.Split('-', StringSplitOptions.TrimEntries);
            if (ends.Length > 2 || !int.TryParse(ends[0], out int from) || !int.TryParse(ends[^1], out int to) || from < 1 || to < from || to > 5000) return null;
            for (int l = from; l <= to; l++) made.Add(l);
        }
        return made.ToList();
    }
}
