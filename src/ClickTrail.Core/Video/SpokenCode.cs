using System.Text;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>
/// Code read the way people say it: <c>x = x + 1</c> is "x equals x plus one", <c>i &lt; 10</c> "i less than 10",
/// <c>List&lt;int&gt;</c> "List of int". Each language has its own words where they differ.
/// </summary>
public static partial class SpokenCode
{
    private enum Family { Usual, Script, Snake, Query, Shell, Markup }

    private static Family Of(string? language) => language?.Trim().ToLowerInvariant() switch
    {
        "javascript" or "js" or "typescript" or "ts" or "jsx" or "tsx" => Family.Script,
        "python" or "py" => Family.Snake,
        "sql" or "tsql" or "plsql" or "mysql" or "postgresql" => Family.Query,
        "bash" or "sh" or "shell" or "powershell" or "ps1" or "cmd" or "console" or "terminal" or "bat" => Family.Shell,
        "html" or "xml" or "xaml" or "svg" => Family.Markup,
        _ => Family.Usual,
    };

    [GeneratedRegex("`([^`]+)`", RegexOptions.CultureInvariant)]
    private static partial Regex Span();

    [GeneratedRegex(@"(?<gap>\s+)|(?<comment>//[^\n]*|/\*.*?\*/)|(?<text>\$?@?""(?:[^""\\]|\\.)*""|'(?:[^'\\]|\\.)*')|(?<number>0[xX][0-9a-fA-F_]+|0[bB][01_]+|\d[\d_]*(?:\.\d[\d_]*)?(?:[eE][+-]?\d+)?[a-zA-Z]{0,2}(?![\w]))|(?<name>[\p{L}_$@][\p{L}\p{Nd}_]*)|(?<sign><=>|===|!==|\*\*=|\?\?=|<<=|>>=|\.\.\.|==|!=|<>|<=|>=|&&|\|\||\+\+|--|\+=|-=|\*=|/=|%=|\?\?|\?\.|=>|->|:=|::|\*\*|<<|>>|\.\.|.)",
        RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Token();

    /// <summary>A narration with the code between backticks written as it is said; plain words between backticks stay as they are.</summary>
    public static string InText(string text, string? language = null) =>
        text.Contains('`', StringComparison.Ordinal) ? Span().Replace(text, m => Say(m.Groups[1].Value, language)) : text;

    /// <summary>A piece of code as it is said.</summary>
    public static string Say(string code, string? language = null)
    {
        code = code.Trim();
        if (SpokenChemistry.OfShown(code) is { } chemistry) return chemistry;
        // A formula ("a² + b²") is said as one.
        if (SpokenMath.Is(code)) return SpokenMath.SayShown(code);
        // Names of languages, versions and plain words are said as they are.
        if (code.All(c => char.IsLetterOrDigit(c) && !char.IsUpper(c) || c == ' ')) return code;
        if (Known(code) is { } known) return known;
        var family = Of(language);
        if (family == Family.Shell) return Tidy(Shell(code));
        if (family == Family.Markup && code.StartsWith('<')) return Tidy(Markup(code));
        var tokens = Token().Matches(code).Where(m => !m.Groups["gap"].Success).ToList();
        var said = new List<string>();
        for (int i = 0; i < tokens.Count; i++)
        {
            var m = tokens[i];
            string v = m.Value;
            string? before = i > 0 ? tokens[i - 1].Value : null, after = i + 1 < tokens.Count ? tokens[i + 1].Value : null;
            bool named = i > 0 && (tokens[i - 1].Groups["name"].Success || before is ")" or "]" or ">");
            bool joined = i > 0 && tokens[i - 1].Index + tokens[i - 1].Length == m.Index;
            if (m.Groups["comment"].Success) { said.Add(", " + v.Trim('/', '*', ' ')); continue; }
            if (m.Groups["text"].Success) { said.Add(v.Trim('$', '@').Trim('"', '\'').Replace("{", " ").Replace("}", " ")); continue; }
            if (m.Groups["number"].Success) { said.Add(Number(v)); continue; }
            if (m.Groups["name"].Success) { said.Add(Name(v)); continue; }
            // A type in angle brackets: List<int>, Dictionary<string, int>.
            if (v == "<" && named && joined && Closing(tokens, i, "<", ">") is { } close && tokens.Skip(i + 1).Take(close - i - 1).All(t => t.Groups["name"].Success || t.Value is "," or "?" or "[" or "]" or "<" or ">" or "."))
            {
                var inside = tokens.Skip(i + 1).Take(close - i - 1).Select(t => t.Groups["name"].Success ? Name(t.Value) : t.Value switch { "," => "and", "<" => "of", "[" => "array", "?" => "or null", _ => "" }).Where(t => t.Length > 0);
                said.Add("of " + string.Join(' ', inside));
                i = close;
                continue;
            }
            switch (v)
            {
                case "(":
                    // A call with something in it: "Write Line of x"; with nothing in it only its name.
                    if (named && joined && after is not (")" or null)) said.Add("of");
                    break;
                case "[":
                    if (after == "]") { said.Add("array"); i++; }
                    else if (named && joined)
                    {
                        int? end = Closing(tokens, i, "[", "]");
                        int colon = end is { } e ? Enumerable.Range(i + 1, Math.Max(0, e - i - 1)).FirstOrDefault(k => tokens[k].Value is ":" or "..", -1) : -1;
                        said.Add(colon > 0 && colon != i + 1 ? "from" : colon > 0 ? "up" : "at");
                    }
                    break;
                case ":" when Inside(tokens, i, "[", "]"): case "..": said.Add("to"); break;
                case ")" or "]" or "{" or "}" or ";" or "\\" or "\"" or "'" or "`": break;
                case "," or ":": said.Add(","); break;
                case ".": said.Add("dot"); break;
                case "-" or "+" when !named && !(i > 0 && (tokens[i - 1].Groups["number"].Success || tokens[i - 1].Groups["text"].Success)): said.Add(v == "-" ? "minus" : "plus"); break;
                case "*" when family == Family.Query && before is not null && before.Equals("select", StringComparison.OrdinalIgnoreCase) || v == "*" && family == Family.Query && before == "(": said.Add("star"); break;
                case "*" or "**" when family == Family.Snake && !named && !(i > 0 && tokens[i - 1].Groups["number"].Success): said.Add(v == "*" ? "star" : "double star"); break;
                default: said.Add(Sign(v, family)); break;
            }
        }
        return Tidy(string.Join(' ', said));
    }

    private static string? Known(string code) => code switch
    {
        "C#" => "C sharp", "F#" => "F sharp", "C++" => "C plus plus", ".NET" => "dot net", "ASP.NET" => "A S P dot net", _ => null,
    };

    private static string Sign(string v, Family family) => v switch
    {
        "=" => "equals", "==" => "is equal to", "===" => "is strictly equal to", "!=" or "<>" => "is not equal to", "!==" => "is strictly not equal to",
        "<" => "less than", ">" => "greater than", "<=" => "less than or equal to", ">=" => "greater than or equal to", "<=>" => "compared with",
        "&&" => "and", "||" => family == Family.Query ? "joined with" : "or", "!" => "not",
        "+" => "plus", "-" => "minus", "*" => "times", "/" => "divided by", "%" => "mod", "**" => "to the power of", "//" => "divided down by",
        "++" => "plus plus", "--" => "minus minus", "+=" => "plus equals", "-=" => "minus equals", "*=" => "times equals", "/=" => "divide equals", "%=" => "mod equals", "**=" => "power equals",
        "??" => "or if null", "??=" => "if null equals", "?." => "dot, if not null,", "?" => family == Family.Usual || family == Family.Script ? "then" : "question mark",
        "=>" => family == Family.Script ? "arrow" : "goes to", "->" => family == Family.Snake ? "returns" : "arrow", ":=" => "becomes", "::" => "double colon",
        "<<" => "shift left", ">>" => "shift right", "<<=" => "shift left equals", ">>=" => "shift right equals",
        "&" => "and", "|" => "or", "^" => "x or", "~" => "tilde", "..." => "dot dot dot", "@" => "at", "#" => "hash", "$" => "dollar", "\\" => "backslash", _ => v,
    };

    /// <summary>"firstName" and "first_name" are "first name", "HttpClient" is "Http Client", "_count" "underscore count".</summary>
    public static string Name(string name)
    {
        var sb = new StringBuilder();
        string n = name.TrimStart('$', '@');
        if (n.StartsWith('_')) sb.Append(n.Length == 1 ? "underscore" : "underscore ");
        n = n.Trim('_');
        for (int i = 0; i < n.Length; i++)
        {
            char c = n[i];
            if (c == '_') { sb.Append(' '); continue; }
            bool starts = i > 0 && char.IsUpper(c) && (char.IsLower(n[i - 1]) || i + 1 < n.Length && char.IsLower(n[i + 1]) && char.IsUpper(n[i - 1]))
                          || i > 0 && char.IsDigit(c) && char.IsLetter(n[i - 1]) && i > 1 && char.IsLower(n[i - 1]);
            if (starts && sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
            sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    private static string Number(string v)
    {
        v = v.Replace("_", "", StringComparison.Ordinal);
        if (v.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return "hex " + string.Join(' ', v[2..].ToCharArray());
        if (v.StartsWith("0b", StringComparison.OrdinalIgnoreCase)) return "binary " + string.Join(' ', v[2..].ToCharArray());
        // "0.1m", "10L" and "2.5f" are said as the number alone.
        return v.TrimEnd('m', 'M', 'l', 'L', 'f', 'F', 'd', 'D', 'u', 'U');
    }

    private static int? Closing(List<Match> tokens, int from, string open, string close)
    {
        int depth = 0;
        for (int i = from; i < tokens.Count; i++)
        {
            if (tokens[i].Value == open) depth++;
            else if (tokens[i].Value == close && --depth == 0) return i;
            else if (open == "<" && tokens[i].Value == ">>" && (depth -= 2) <= 0) return i;
        }
        return null;
    }

    private static bool Inside(List<Match> tokens, int at, string open, string close)
    {
        int depth = 0;
        for (int i = at - 1; i >= 0; i--)
        {
            if (tokens[i].Value == close) depth++;
            else if (tokens[i].Value == open && depth-- == 0) return true;
        }
        return false;
    }

    private static string Shell(string code)
    {
        var said = new List<string>();
        foreach (var raw in code.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            switch (raw)
            {
                case "|": said.Add("pipe"); continue;
                case ">": said.Add("into"); continue;
                case ">>": said.Add("added to"); continue;
                case "<": said.Add("from"); continue;
                case "&&": said.Add("and then"); continue;
                case "||": said.Add("or else"); continue;
                case ".": said.Add("dot"); continue;
                case "..": said.Add("dot dot"); continue;
                case "~": said.Add("home"); continue;
                case "=": said.Add("equals"); continue;
            }
            string v = raw.Trim('"', '\'');
            var sb = new StringBuilder();
            if (v.StartsWith("--", StringComparison.Ordinal)) { sb.Append("dash dash "); v = v[2..]; }
            else if (v.StartsWith('-') && v.Length > 1) { sb.Append("dash "); v = v[1..]; }
            else if (v.StartsWith('$')) v = v[1..];
            foreach (Match m in Regex.Matches(v, @"[\p{L}\p{Nd}_]+|.", RegexOptions.CultureInvariant))
                sb.Append(char.IsLetterOrDigit(m.Value[0]) || m.Value[0] == '_' ? Name(m.Value) : m.Value switch
                {
                    "." => " dot ", "/" => " slash ", "\\" => " backslash ", ":" => " colon ", "=" => " equals ", "-" => " ", "@" => " at ", "*" => " star ", "+" => " plus ", "%" => " percent ", "#" => " hash ", _ => " ",
                });
            said.Add(sb.ToString());
        }
        return string.Join(' ', said);
    }

    private static string Markup(string code)
    {
        var m = Regex.Match(code, @"^<(?<end>/?)(?<name>[\w:.-]+)(?<rest>[^>]*)>$", RegexOptions.CultureInvariant);
        if (!m.Success) return Regex.Replace(code, @"[<>/=""']+", " ");
        var with = Regex.Matches(m.Groups["rest"].Value, @"([\w:-]+)(?:\s*=\s*[""']?([^""'\s]+)[""']?)?", RegexOptions.CultureInvariant)
            .Select(a => a.Groups[2].Success ? Name(a.Groups[1].Value) + " equals " + a.Groups[2].Value : Name(a.Groups[1].Value)).ToList();
        return (m.Groups["end"].Length > 0 ? "closing " : "") + Name(m.Groups["name"].Value) + " tag" + (with.Count > 0 ? ", " + string.Join(", ", with) : "");
    }

    private static string Tidy(string s)
    {
        s = Regex.Replace(s, @"\s+", " ", RegexOptions.CultureInvariant).Trim();
        s = Regex.Replace(s, @"\s+,", ",", RegexOptions.CultureInvariant);
        return Regex.Replace(s, @"(,\s*)+(?=,)|^[,\s]+|[,\s]+$", "", RegexOptions.CultureInvariant);
    }
}
