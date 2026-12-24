using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>A part of a file in the indented notation: a value, a list, or names with their parts; and the lines it stands on (1 = the first).</summary>
internal sealed class IndentedNode
{
    public int From { get; set; }
    public int To { get; set; }
    public string? Text { get; set; }
    public List<IndentedNode>? Items { get; set; }
    public List<(string Key, IndentedNode Value)>? Pairs { get; set; }

    public IndentedNode? this[string key] => Pairs?.LastOrDefault(p => p.Key == key).Value;

    /// <summary>A value on its own or the values of a list: "a" and [a, b] are both words.</summary>
    public IReadOnlyList<string> Words =>
        Text is { Length: > 0 } one ? new[] { one } : Items is { } items ? items.Select(i => i.Text).OfType<string>().Where(t => t.Length > 0).ToList() : Array.Empty<string>();

    public IndentedNode At(int from, int to) => new() { From = from, To = to, Text = Text, Items = Items, Pairs = Pairs };
}

/// <summary>
/// Reads the indented notation pipelines and settings are written in ("name: value", "- item", what belongs to it further
/// in): as much of it as such files use. Anchors and what refers to them, long texts ("|" and "&gt;"), lists and names on
/// one line and comments are read; what cannot be read is said with its line.
/// </summary>
internal sealed class IndentedText
{
    private readonly string[] _lines;
    private readonly Dictionary<string, IndentedNode> _named = new(StringComparer.Ordinal);
    private readonly List<string> _problems = new();
    private int _at;     // the line being read (from 0)
    private int _last;   // the last line with something on it that was read (from 1)
    private int _deep;

    private IndentedText(IEnumerable<string> lines) => _lines = lines.Select(l => (l ?? "").TrimEnd('\r', ' ')).ToArray();

    public static (IndentedNode Root, IReadOnlyList<string> Problems) Read(IEnumerable<string> lines)
    {
        var r = new IndentedText(lines);
        for (int i = 0; i < r._lines.Length; i++)
        {
            var inset = r._lines[i].TakeWhile(char.IsWhiteSpace).ToList();
            if (inset.Contains('\t') && r._lines[i].Trim().Length > 0) { r._problems.Add($"line {i + 1} is moved in with a tab: this notation wants spaces"); return (new IndentedNode(), r._problems); }
        }
        var root = r.Block(0) ?? new IndentedNode();
        if (r.Skip() && r._problems.Count == 0) r._problems.Add($"line {r._at + 1} cannot be read (\"{Short(r._lines[r._at].Trim())}\"): it is moved in differently from what stands around it");
        return (root, r._problems);
    }

    internal static string Short(string text) => text.Length <= 42 ? text : text[..40].TrimEnd() + "…";

    private static int In(string line) => line.Length - line.TrimStart(' ').Length;

    /// <summary>On to the next line with something on it; false at the end.</summary>
    private bool Skip()
    {
        while (_at < _lines.Length)
        {
            string t = _lines[_at].Trim();
            if (t.Length > 0 && t[0] != '#' && t is not ("---" or "...")) return true;
            _at++;
        }
        return false;
    }

    private string Now => Bare(_lines[_at].Trim());

    /// <summary>A line without the comment at its end.</summary>
    private static string Bare(string text)
    {
        char quote = '\0';
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (quote != '\0') { if (ch == '\\' && quote == '"') i++; else if (ch == quote) quote = '\0'; continue; }
            if (ch is '"' or '\'')
            {
                // Only a quote where a value starts holds a text together; one inside words is a letter like any other.
                int k = i - 1;
                while (k >= 0 && text[k] == ' ') k--;
                if (k < 0 || text[k] is ':' or '-' or '[' or ',' or '{') quote = ch;
            }
            else if (ch == '#' && (i == 0 || text[i - 1] == ' ')) return text[..i].TrimEnd();
        }
        return text;
    }

    /// <summary>"name: the rest" as its two parts; null when it is not a name with something after it.</summary>
    private static (string Key, string Value)? KeyOf(string text)
    {
        if (text.Length == 0 || text[0] is '[' or '{' or '#') return null;
        if (text[0] is '"' or '\'')
        {
            int end = text.IndexOf(text[0], 1);
            if (end < 0) return null;
            string after = text[(end + 1)..].TrimStart();
            return after == ":" || after.StartsWith(": ", StringComparison.Ordinal) ? (text[1..end], after[1..].Trim()) : null;
        }
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '$' && text.AsSpan(i).StartsWith("${{")) { int end = text.IndexOf("}}", i, StringComparison.Ordinal); if (end < 0) return null; i = end + 1; continue; }
            if (text[i] == ':' && (i + 1 == text.Length || text[i + 1] == ' ')) return i == 0 ? null : (text[..i].TrimEnd(), text[(i + 1)..].Trim());
        }
        return null;
    }

    private static bool Dash(string text) => text == "-" || text.StartsWith("- ", StringComparison.Ordinal);

    /// <summary>What starts at the next line, when that is moved in at least this far.</summary>
    private IndentedNode? Block(int least)
    {
        if (!Skip() || In(_lines[_at]) < least) return null;
        if (++_deep > 60) { _deep--; _at = _lines.Length; _problems.Add("it goes too many levels in to be read"); return null; }
        try
        {
            int inset = In(_lines[_at]);
            string text = Now;
            if (Dash(text)) return List(inset);
            return KeyOf(text) is null ? Value(text, inset - 1) : Names(inset);
        }
        finally { _deep--; }
    }

    private IndentedNode List(int inset)
    {
        var made = new IndentedNode { Items = new(), From = _at + 1 };
        while (Skip() && In(_lines[_at]) == inset && Dash(Now))
        {
            int from = _at + 1;
            string rest = Now[1..].TrimStart();
            IndentedNode one;
            if (rest.Length == 0) { _last = from; _at++; one = Block(inset + 1) ?? new IndentedNode(); }
            else if (Dash(rest) || KeyOf(rest) is not null)
            {
                // The dash is read: what stands after it is a block of its own, as far in as it stands.
                string line = _lines[_at];
                _lines[_at] = line[..inset] + " " + line[(inset + 1)..];
                one = Block(inset + 1) ?? new IndentedNode();
            }
            else one = Value(rest, inset);
            made.Items.Add(one.At(from, _last));
        }
        made.To = _last;
        return made;
    }

    private IndentedNode Names(int inset)
    {
        var made = new IndentedNode { Pairs = new(), From = _at + 1 };
        while (Skip() && In(_lines[_at]) == inset && !Dash(Now) && KeyOf(Now) is var (key, rest))
        {
            int from = _at + 1;
            string? name = null;
            if (rest.StartsWith('&'))
            {
                int space = rest.IndexOf(' ');
                name = space < 0 ? rest[1..] : rest[1..space];
                rest = space < 0 ? "" : rest[space..].Trim();
            }
            IndentedNode value;
            if (rest.Length > 0) value = Value(rest, inset);
            else
            {
                _last = from;
                _at++;
                // What belongs to it stands further in; a list may also stand right under its name.
                value = !Skip() ? new IndentedNode() : In(_lines[_at]) > inset ? Block(inset + 1) ?? new IndentedNode()
                    : In(_lines[_at]) == inset && Dash(Now) ? List(inset) : new IndentedNode();
            }
            value = value.At(from, _last);
            if (name is not null) _named[name] = value;
            // "<<" takes in the names of another part; those written here win.
            if (key == "<<" && value.Pairs is { } taken) made.Pairs.InsertRange(0, taken.Select(t => (t.Key, t.Value.At(from, from))));
            else made.Pairs.Add((key, value));
        }
        made.To = _last;
        return made;
    }

    /// <summary>A value that starts on this line: a text, a long text under it, a list or names on one line, or a word for another part.</summary>
    private IndentedNode Value(string text, int inset)
    {
        int from = _at + 1;
        _last = from;
        _at++;
        if (text[0] is '|' or '>' && text.Length <= 3 && text.Skip(1).All(c => c is '-' or '+' || char.IsAsciiDigit(c)))
        {
            var long_ = new List<string>();
            while (_at < _lines.Length && (_lines[_at].Trim().Length == 0 || In(_lines[_at]) > inset))
            {
                if (_lines[_at].Trim().Length > 0) _last = _at + 1;
                long_.Add(_lines[_at++]);
            }
            while (long_.Count > 0 && long_[^1].Trim().Length == 0) long_.RemoveAt(long_.Count - 1);
            int least = long_.Where(l => l.Trim().Length > 0).Select(In).DefaultIfEmpty(0).Min();
            return new IndentedNode { From = from, To = _last, Text = string.Join(text[0] == '|' ? "\n" : " ", long_.Select(l => l.Length > least ? l[least..] : "")) };
        }
        if (text[0] == '*' && text.Length > 1 && !text.Contains(' '))
        {
            if (_named.TryGetValue(text[1..], out var known)) return known.At(from, from);
            _problems.Add($"line {from} refers to \"{text}\", which is not in the file before it");
            return new IndentedNode { From = from, To = from };
        }
        // A text goes on over the lines further in; a list or names in brackets until they close.
        var whole = new StringBuilder(text);
        while (_at < _lines.Length && (text[0] is '[' or '{' ? Open(whole.ToString()) : text[0] is '"' or '\'' ? !Closed(whole.ToString()) : Skip() && In(_lines[_at]) > inset))
        {
            string more = Now;
            if (more.Length > 0) { whole.Append(' ').Append(more); _last = _at + 1; }
            _at++;
        }
        string all = whole.ToString();
        if (text[0] is '[' or '{')
        {
            int i = 0;
            var read = Inline(all, ref i, from);
            read.To = _last;
            return read;
        }
        return new IndentedNode { From = from, To = _last, Text = Plain(all) };
    }

    private static bool Closed(string text) => text.Length > 1 && text[^1] == text[0];

    /// <summary>Whether brackets that were opened are still open.</summary>
    private static bool Open(string text)
    {
        int deep = 0;
        char quote = '\0';
        foreach (char ch in text)
        {
            if (quote != '\0') { if (ch == quote) quote = '\0'; }
            else if (ch is '"' or '\'') quote = ch;
            else if (ch is '[' or '{') deep++;
            else if (ch is ']' or '}') deep--;
        }
        return deep > 0;
    }

    /// <summary>A text without its quotes.</summary>
    private static string Plain(string text)
    {
        text = text.Trim();
        if (text.Length > 1 && text[0] == '"' && text[^1] == '"') return text[1..^1].Replace("\\\"", "\"").Replace("\\n", "\n").Replace("\\\\", "\\");
        if (text.Length > 1 && text[0] == '\'' && text[^1] == '\'') return text[1..^1].Replace("''", "'");
        return text is "~" or "null" ? "" : text;
    }

    /// <summary>[a, b] and { a: b } on one line.</summary>
    private IndentedNode Inline(string text, ref int i, int line, int deep = 0)
    {
        var made = new IndentedNode { From = line, To = line };
        while (i < text.Length && text[i] == ' ') i++;
        if (i >= text.Length || deep > 20) { i = text.Length; return made; }
        char open = text[i];
        if (open is not ('[' or '{'))
        {
            int start = i;
            char quote = open is '"' or '\'' ? open : '\0';
            if (quote != '\0') i++;
            while (i < text.Length && (quote != '\0' ? text[i] != quote : text[i] is not (',' or ']' or '}') && !(text[i] == ':' && i + 1 < text.Length && text[i + 1] == ' '))) i++;
            if (quote != '\0' && i < text.Length) i++;
            made.Text = Plain(text[start..i]);
            return made;
        }
        char close = open == '[' ? ']' : '}';
        if (open == '[') made.Items = new(); else made.Pairs = new();
        i++;
        while (i < text.Length)
        {
            while (i < text.Length && text[i] is ' ' or ',') i++;
            if (i >= text.Length || text[i] == close) { i++; break; }
            int was = i;
            var one = Inline(text, ref i, line, deep + 1);
            if (open == '[') made.Items!.Add(one);
            else
            {
                while (i < text.Length && text[i] == ' ') i++;
                var value = new IndentedNode { From = line, To = line };
                if (i < text.Length && text[i] == ':') { i++; value = Inline(text, ref i, line, deep + 1); }
                made.Pairs!.Add((one.Text ?? "", value));
            }
            if (i == was) i++;   // a bracket that does not belong: read past it
        }
        return made;
    }
}
