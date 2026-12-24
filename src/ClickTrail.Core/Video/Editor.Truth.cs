using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>
/// Works out what a simple line of code does with values that are known: what it puts in a variable, gives back, prints, hands
/// over or raises. So what a lesson shows can be compared with its code. What it is not sure of is null, never a guess.
/// </summary>
internal static partial class EditorTruth
{
    /// <summary>The value of a variable, as it is shown; null when it is not known.</summary>
    public delegate string? Known(string name);

    /// <summary>Division gives a fraction in these languages; in the others two whole numbers give a whole one.</summary>
    public static bool Divides(string? language) => (language ?? "").Trim().ToLowerInvariant() is "python" or "py" or "javascript" or "js" or "jsx" or "typescript" or "ts" or "tsx";
    private static bool Marked(string? language) => (language ?? "").Trim().ToLowerInvariant() is "python" or "py";

    // ------------------------------------------------------------------ numbers

    /// <summary>A number, and whether its type is a whole number: not known for a variable that shows as 4.</summary>
    private readonly record struct Number(decimal Value, bool? Whole);

    /// <summary>A sum of numbers and known variables with + − * / % and brackets.</summary>
    private static Number? Sum(string text, Known known, string? language)
    {
        var t = CodeReader.Split(new[] { text }, Marked(language));
        int at = 0;
        bool failed = false;
        bool real = Divides(language), python = Marked(language);
        string Next() => at < t.Count ? t[at].Text : "";

        Number Fail() { failed = true; return default; }

        static bool? Both(bool? a, bool? b) => a == false || b == false ? false : a == true && b == true ? true : null;

        Number Single()
        {
            string s = Next();
            if (s == "-") { at++; var n = Single(); return n with { Value = -n.Value }; }
            if (s == "+") { at++; return Single(); }
            if (s == "(") { at++; var n = Added(); if (Next() != ")") return Fail(); at++; return n; }
            if (s.Length == 0) return Fail();
            at++;
            if (char.IsDigit(s[0]))
            {
                string bare = s.Replace("_", "", StringComparison.Ordinal).TrimEnd('m', 'M', 'f', 'F', 'd', 'D', 'l', 'L', 'u', 'U');
                if (!decimal.TryParse(bare, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal v)) return Fail();
                return new Number(v, !bare.Contains('.', StringComparison.Ordinal) && !bare.Contains('e', StringComparison.OrdinalIgnoreCase) && s[^1] is not ('m' or 'M' or 'f' or 'F' or 'd' or 'D'));
            }
            // "order.Total", "Sum(…)" and "args[0]" are more than a name.
            if (!t[at - 1].Word || Next() is "." or "(" or "[" or "?." || known(s) is not { } value || !decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal shown)) return Fail();
            return new Number(shown, value.Contains('.', StringComparison.Ordinal) ? false : null);
        }

        Number Times()
        {
            var a = Single();
            while (!failed && Next() is "*" or "/" or "%")
            {
                string sign = Next();
                at++;
                bool floor = sign == "/" && python && Next() == "/";
                if (floor) at++;
                var b = Single();
                if (failed) break;
                if (sign == "*") { a = new Number(a.Value * b.Value, Both(a.Whole, b.Whole)); continue; }
                if (b.Value == 0) return Fail();
                decimal divided = a.Value / b.Value;
                bool exact = divided == decimal.Truncate(divided);
                // Below zero the languages do not agree on what is left over.
                if (floor || sign == "%") { if (a.Value < 0 || b.Value < 0) return Fail(); a = new Number(floor ? decimal.Truncate(divided) : a.Value % b.Value, Both(a.Whole, b.Whole)); }
                else if (real || exact || a.Whole == false || b.Whole == false) a = new Number(divided, real ? false : Both(a.Whole, b.Whole));
                else if (a.Whole == true && b.Whole == true) a = new Number(decimal.Truncate(divided), true);
                else return Fail();
            }
            return a;
        }

        Number Added()
        {
            var a = Times();
            while (!failed && Next() is "+" or "-")
            {
                bool more = Next() == "+";
                at++;
                var b = Times();
                a = new Number(more ? a.Value + b.Value : a.Value - b.Value, Both(a.Whole, b.Whole));
            }
            return a;
        }

        try
        {
            var n = Added();
            if (failed || at < t.Count) return null;
            // Past the largest whole number it starts again at the smallest in some languages, and is no longer exact in others.
            bool large = python ? false : real ? Math.Abs(n.Value) > 9007199254740991m : n.Whole != false && Math.Abs(n.Value) > int.MaxValue;
            return large ? null : n;
        }
        catch (OverflowException) { return null; }
    }

    /// <summary>One of the variables has a type that holds only small numbers, or none below 0.</summary>
    public static bool Small(IEnumerable<string> names, IEnumerable<string> lines)
    {
        string any = string.Join('|', names.Select(Regex.Escape));
        return any.Length > 0 && lines.Any(l => Regex.IsMatch(l, $@"\b(?:s?byte|u?short|uint|ulong|char|float|Byte|Short|[iu](?:8|16)|u(?:32|64))\s+(?:{any})\b", RegexOptions.CultureInvariant));
    }

    private static string Say(decimal n) => Math.Round(n, 6).ToString("0.######", CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ what an expression is

    private static bool Quoted(string s) => s.Length > 1 && s[0] is '"' or '\'' or '`' && s[^1] == s[0] && s.IndexOf(s[0], 1) == s.Length - 1 && !s.Contains('\\', StringComparison.Ordinal);

    /// <summary>What an expression gives: a number, a text (in its quotes), true, false or null, a sum, or what a variable is.</summary>
    public static string? Value(string expression, Known known, string? language)
    {
        string s = expression.Trim();
        if (s.Length == 0) return null;
        if (Quoted(s) && !(s[0] == '`' && s.Contains("${", StringComparison.Ordinal))) return s;
        if (s is "true" or "false" or "True" or "False" or "null" or "None") return s;
        if (Name().IsMatch(s)) return known(s);
        return Sum(s, known, language) is { } n ? Say(n.Value) : null;
    }

    [GeneratedRegex(@"^[A-Za-z_]\w*$", RegexOptions.CultureInvariant)]
    private static partial Regex Name();

    /// <summary>A line without the comment behind it and the spaces before it.</summary>
    private static string Bare(string line, string? language)
    {
        var t = CodeReader.Split(new[] { line }, Marked(language));
        return t.Count == 0 ? "" : line[t[0].Letter..Math.Min(line.Length, t[^1].End)];
    }

    // ------------------------------------------------------------------ what a line does

    [GeneratedRegex(@"^(?:(?<type>[A-Za-z_][\w.<>\[\],? ]*?)\s+)?(?<name>[A-Za-z_]\w*)\s*(?::\s*[\w<>\[\]|. ]+?)?\s*(?<sign>\+\+|--|[-+*/%]?=)(?![=>])\s*(?<right>[^;]*?)\s*;?$", RegexOptions.CultureInvariant)]
    private static partial Regex Puts();

    /// <summary>"total += price;": the variable a line sets and what is put in it.</summary>
    public static (string Name, string Value)? Assigned(string line, Known before, Known now, string? language)
    {
        var m = Puts().Match(Bare(line, language));
        if (!m.Success) return null;
        string name = m.Groups["name"].Value, sign = m.Groups["sign"].Value, right = m.Groups["right"].Value;
        // On the right the variable is still what it was.
        string? Was(string n) => n == name ? before(n) : now(n);
        if (sign is "++" or "--")
            return right.Length == 0 && Sum($"{name} {sign[0]} 1", Was, language) is { } one ? (name, Say(one.Value)) : null;
        if (right.Length == 0) return null;
        if (sign == "=") return Value(right, Was, language) is { } value ? (name, value) : null;
        return Sum($"{name} {sign[0]} ({right})", Was, language) is { } made ? (name, Say(made.Value)) : null;
    }

    /// <summary>The variable that takes what a call gives back ("decimal less = Discount(sum);"), when that is all the line does.</summary>
    public static string? Takes(string line, string method, string? language)
    {
        var m = Puts().Match(Bare(line, language));
        return m.Success && m.Groups["sign"].Value == "=" && Regex.IsMatch(m.Groups["right"].Value, $@"^(?:await\s+)?(?:\w+\.)*{Regex.Escape(method)}\([^()]*\)$", RegexOptions.CultureInvariant) ? m.Groups["name"].Value : null;
    }

    /// <summary>"return sum - less;": what comes back.</summary>
    public static string? Returned(string line, Known known, string? language)
    {
        string s = Bare(line, language).TrimEnd(';', ' ');
        return s.StartsWith("return ", StringComparison.Ordinal) && !s.Contains(';', StringComparison.Ordinal) ? Value(s[7..], known, language) : null;
    }

    [GeneratedRegex(@"^(?:throw\s+(?:new\s+)?|raise\s+)(?<type>[A-Za-z_]\w*)\s*(?:\(\s*(?:""(?<text>[^""\\{}]*)""|'(?<text>[^'\\{}]*)')?\s*\))?\s*;?$", RegexOptions.CultureInvariant)]
    private static partial Regex Raises();

    /// <summary>"throw new StockException("none left");": the error a line raises, "StockException: none left"; and only its type when its words are made up as it runs.</summary>
    public static (string Type, string? Error)? Raised(string line, string? language)
    {
        string s = Bare(line, language);
        // "throw error;" raises again what was caught before: its type is not on the line.
        if (Raises().Match(s) is { Success: true } m && (s.Contains('(', StringComparison.Ordinal) || char.IsUpper(m.Groups["type"].Value[0]))) return (m.Groups["type"].Value, m.Groups["text"].Success ? $"{m.Groups["type"].Value}: {m.Groups["text"].Value}" : m.Groups["type"].Value);
        return Regex.Match(s, @"^(?:throw\s+new|raise)\s+(?<type>[A-Za-z_]\w*)\s*\(", RegexOptions.CultureInvariant) is { Success: true } only ? (only.Groups["type"].Value, null) : null;
    }

    [GeneratedRegex(@"^(?:(?:(?:System\.)?Console\.)?WriteLine|(?:System\.)?Console\.Write|System\.out\.print(?:ln)?|console\.(?:log|info|warn|error)|fmt\.Println|println?|print|puts)\s*\((?<what>.*)\)\s*;?$", RegexOptions.CultureInvariant)]
    private static partial Regex Prints();

    /// <summary>What a line prints: a text with known variables in it, or a known value.</summary>
    public static string? Printed(string line, Known known, string? language)
    {
        var m = Prints().Match(Bare(line, language));
        if (!m.Success) return null;
        string what = m.Groups["what"].Value.Trim();
        var parts = Apart(what, '+');
        if (parts.Count > 1 && parts.Any(p => Quoted(p)))
        {
            // "Paid " + total
            var made = new StringBuilder();
            foreach (var part in parts) { if (Text(part, known, language) is not { } said) return null; made.Append(said); }
            return made.ToString();
        }
        var several = Apart(what, ',');
        if (several.Count == 1) return Text(what, known, language);
        // print("Total:", total) puts a space between them.
        if (!Divides(language) || several.Any(p => p.Contains('=', StringComparison.Ordinal) && !Quoted(p))) return null;
        var words = several.Select(p => Text(p, known, language)).ToList();
        return words.Contains(null) ? null : string.Join(' ', words);
    }

    /// <summary>An expression as it reads when it is printed: a text without its quotes, with known variables put in.</summary>
    public static string? Text(string part, Known known, string? language)
    {
        string s = part.Trim();
        // $"Paid {total}", f"Paid {total}" and `Paid ${total}`
        string? inside = s.Length > 2 && s[0] is '$' or 'f' && Quoted(s[1..]) ? s[2..^1] : s.Length > 1 && s[0] == '`' && Quoted(s) ? s[1..^1].Replace("${", "{", StringComparison.Ordinal) : null;
        if (inside is not null)
        {
            bool sure = !inside.Contains("{{", StringComparison.Ordinal);
            string made = Regex.Replace(inside, @"\{([^{}]*)\}", x =>
            {
                if (Name().IsMatch(x.Groups[1].Value) && known(x.Groups[1].Value) is { } v) return v.Trim('"', '\'');
                sure = false;
                return "";
            }, RegexOptions.CultureInvariant);
            return sure ? made : null;
        }
        // The languages do not agree on how true, false and nothing are printed.
        return Value(s, known, language) is { } value && value.ToLowerInvariant() is not ("true" or "false" or "null" or "none") ? value.Trim('"', '\'', '`') : null;
    }

    /// <summary>What each of a method's names is given by a call: "Discount(200)" with "Discount(decimal sum)" is sum = 200.</summary>
    public static IReadOnlyList<(string Name, string Value)> Handed(string line, string method, string declaration, Known known, string? language)
    {
        var made = new List<(string, string)>();
        string s = Bare(line, language);
        if (Regex.Match(s, $@"(?<!\w){Regex.Escape(method)}\(", RegexOptions.CultureInvariant) is not { Success: true } m) return made;
        int from = m.Index + m.Length, deep = 1, to = from;
        while (to < s.Length && (deep += s[to] == '(' ? 1 : s[to] == ')' ? -1 : 0) > 0) to++;
        if (to >= s.Length) return made;
        var given = Apart(s[from..to], ',');
        var names = Parameters(declaration, language);
        for (int i = 0; i < Math.Min(given.Count, names.Count); i++) if (Value(given[i], known, language) is { } value) made.Add((names[i], value));
        return made;
    }

    /// <summary>The names a method gives to what it is handed.</summary>
    public static List<string> Parameters(string declaration, string? language)
    {
        int open = declaration.IndexOf('('), close = declaration.IndexOf(')', Math.Max(0, open)), arrow = declaration.IndexOf("=>", StringComparison.Ordinal);
        // twice = n => n * 2
        if (arrow >= 0 && (open < 0 || arrow < open)) return new() { declaration[..arrow].Trim().Split(' ', '=')[^1] };
        if (open < 0 || close < 0) return new();
        return declaration[(open + 1)..close].Split(',').Select(p =>
        {
            string one = p.Split('=')[0];
            if (one.Contains(':', StringComparison.Ordinal)) one = one.Split(':')[0];
            var parts = one.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 0 ? "" : parts[^1].TrimEnd('?');
        }).Where(p => p.Length > 0 && !(Marked(language) && p is "self" or "cls")).ToList();
    }

    /// <summary>Takes a text apart at a sign that stands in no brackets and no quotes.</summary>
    private static List<string> Apart(string text, char sign)
    {
        var made = new List<string>();
        int deep = 0, from = 0;
        char quote = '\0';
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
            if (c is '"' or '\'' or '`') quote = c;
            else if (c is '(' or '[' or '{') deep++;
            else if (c is ')' or ']' or '}') deep--;
            else if (c == sign && deep == 0) { made.Add(text[from..i].Trim()); from = i + 1; }
        }
        made.Add(text[from..].Trim());
        return made;
    }

    // ------------------------------------------------------------------ comparing

    private static decimal? Plain(string s) => decimal.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal n) ? n : null;

    /// <summary>
    /// Whether what is shown is something else than what was worked out. A number written in a way of its own ("₹200") and a
    /// text cut short ("Lam…") cannot be judged.
    /// </summary>
    public static bool Contradicts(string shown, string worked)
    {
        if (Plain(worked) is { } right)
        {
            if (Plain(shown) is not { } said) return false;
            // 33.33 is 33.333333 as people write it; a number that is far from 0 is not held exactly by every type.
            int point = shown.IndexOf('.'), places = point < 0 ? 0 : shown.Trim().Length - shown.Trim().IndexOf('.') - 1;
            decimal free = places > 0 ? 0.5m / (decimal)Math.Pow(10, Math.Min(places, 6)) + 0.0000001m : 0.000001m;
            return Math.Abs(said - right) > Math.Max(free, Math.Abs(right) > 16_777_216m && right != decimal.Truncate(right) ? Math.Abs(right) * 0.000001m : 0);
        }
        if (shown.Contains('…', StringComparison.Ordinal) || shown.Contains("...", StringComparison.Ordinal)) return false;
        return !shown.Trim().Trim('"', '\'', '`').Equals(worked.Trim().Trim('"', '\'', '`'), worked.Trim().Length > 0 && worked.Trim()[0] is '"' or '\'' or '`' ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"(?<![\w.])\d+\.\d*?(?<zeros>0+)(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex Zeros();

    /// <summary>The same for a line that is printed: 180 and 180.0 are the same number.</summary>
    public static bool PrintsElse(string shown, string worked)
    {
        static string Even(string s) => Zeros().Replace(s, x => x.Value[..^x.Groups["zeros"].Length].TrimEnd('.')).Trim();
        return Even(shown) != Even(worked);
    }
}
