using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>What a part of an expression does with the values that go into it.</summary>
internal enum LogicOp { Input, Constant, Not, And, Nand, Xor, Xnor, Or, Nor, Implies, Same }

/// <summary>An expression of true and false, or a part of one.</summary>
/// <param name="Name">An input's name, or "0" or "1" for a constant.</param>
/// <param name="Bracketed">Its author put it in brackets.</param>
internal sealed record LogicPart(LogicOp Op, string Name, IReadOnlyList<LogicPart> Args, bool Bracketed = false)
{
    /// <summary>The same for two parts that say the same in the same way, whatever their signs.</summary>
    public string Key { get; } = Op is LogicOp.Input or LogicOp.Constant ? Name.ToLowerInvariant() : $"{Op}({string.Join(",", Args.Select(a => a.Key))})";
    public bool Leaf => Op is LogicOp.Input or LogicOp.Constant;

    public bool At(Func<string, bool> input) => Op switch
    {
        LogicOp.Input => input(Name),
        LogicOp.Constant => Name == "1",
        LogicOp.Not => !Args[0].At(input),
        LogicOp.And => Args.All(a => a.At(input)),
        LogicOp.Nand => !Args.All(a => a.At(input)),
        LogicOp.Or => Args.Any(a => a.At(input)),
        LogicOp.Nor => !Args.Any(a => a.At(input)),
        LogicOp.Xor => Args.Count(a => a.At(input)) % 2 == 1,
        LogicOp.Xnor => Args.Count(a => a.At(input)) % 2 == 0,
        LogicOp.Implies => !Args[0].At(input) || Args[1].At(input),
        _ => Args[0].At(input) == Args[1].At(input),
    };

    /// <summary>This part and everything in it, each thing after what goes into it.</summary>
    public IEnumerable<LogicPart> Inside() => Args.SelectMany(a => a.Inside()).Append(this);
}

/// <summary>Reads and writes expressions of true and false: with words, with the signs of logic, of code or of algebra.</summary>
internal static class LogicText
{
    public static readonly IReadOnlyList<string> Styles = new[] { "words", "logic", "code", "algebra" };

    private static readonly Dictionary<string, LogicOp> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        ["and"] = LogicOp.And, ["or"] = LogicOp.Or, ["not"] = LogicOp.Not, ["nand"] = LogicOp.Nand, ["nor"] = LogicOp.Nor,
        ["xor"] = LogicOp.Xor, ["xnor"] = LogicOp.Xnor, ["implies"] = LogicOp.Implies, ["iff"] = LogicOp.Same,
    };

    // The longer ones first, so that "<->" is not read as "<" and "->".
    private static readonly (string Text, LogicOp Op, string Style)[] Signs =
    {
        ("<->", LogicOp.Same, "logic"), ("<=>", LogicOp.Same, "logic"), ("==", LogicOp.Same, "code"), ("!=", LogicOp.Xor, "code"), ("->", LogicOp.Implies, "logic"), ("=>", LogicOp.Implies, "logic"),
        ("&&", LogicOp.And, "code"), ("||", LogicOp.Or, "code"), ("∧", LogicOp.And, "logic"), ("∨", LogicOp.Or, "logic"), ("¬", LogicOp.Not, "logic"), ("⊕", LogicOp.Xor, ""), ("⊻", LogicOp.Xor, "logic"),
        ("⊙", LogicOp.Xnor, ""), ("⊼", LogicOp.Nand, "logic"), ("↑", LogicOp.Nand, "logic"), ("⊽", LogicOp.Nor, "logic"), ("↓", LogicOp.Nor, "logic"), ("→", LogicOp.Implies, "logic"), ("⇒", LogicOp.Implies, "logic"),
        ("↔", LogicOp.Same, "logic"), ("⇔", LogicOp.Same, "logic"), ("≡", LogicOp.Same, "logic"), ("·", LogicOp.And, "algebra"), ("⋅", LogicOp.And, "algebra"), ("*", LogicOp.And, "algebra"), ("+", LogicOp.Or, "algebra"),
        ("&", LogicOp.And, "code"), ("|", LogicOp.Or, "code"), ("!", LogicOp.Not, "code"), ("~", LogicOp.Not, "logic"), ("^", LogicOp.Xor, "code"), ("=", LogicOp.Same, "algebra"),
    };

    private readonly record struct Token(string Text, LogicOp? Op, bool Open = false, bool Close = false, bool After = false);

    /// <summary>What an expression says, how it is written, or what is wrong with it.</summary>
    public static (LogicPart? Part, string Style, string? Wrong) Read(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (null, "words", "is empty: write one such as \"A and (B or not C)\".");
        var tokens = new List<Token>();
        string style = "";
        bool words = false;
        for (int i = 0; i < text.Length;)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c is '(' or '[' or '{') { tokens.Add(new Token("(", null, Open: true)); i++; continue; }
            if (c is ')' or ']' or '}') { tokens.Add(new Token(")", null, Close: true)); i++; continue; }
            if (c is '\'' or '′' or '’') { tokens.Add(new Token("'", LogicOp.Not, After: true)); if (style == "") style = "algebra"; i++; continue; }
            if (char.IsLetterOrDigit(c) || c == '_')
            {
                int from = i;
                while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++;
                string word = text[from..i];
                if (Words.TryGetValue(word, out var op)) { tokens.Add(new Token(word.ToLowerInvariant(), op)); words = true; if (style == "") style = "words"; }
                else tokens.Add(new Token(word, null));
                continue;
            }
            var sign = Signs.FirstOrDefault(s => string.CompareOrdinal(text, i, s.Text, 0, s.Text.Length) == 0);
            if (sign.Text is null) return (null, "words", $"\"{c}\" is not a sign that is known here: write and, or, not, nand, nor, xor, xnor, implies or iff (or ∧ ∨ ¬ ⊕ → ↔, && || ! ^, · + ').");
            tokens.Add(new Token(sign.Text, sign.Op));
            if (style == "") style = sign.Style;
            i += sign.Text.Length;
        }
        // Written as algebra, AB means A · B.
        bool joined = !words && style == "algebra";
        if (joined)
            tokens = tokens.SelectMany(t => t.Op is null && t is { Open: false, Close: false } && t.Text.Length is > 1 and <= 4 && t.Text.All(char.IsAsciiLetterUpper) ? t.Text.Select(l => new Token(l.ToString(), null)) : new[] { t }).ToList();
        var reader = new Reader(tokens, joined);
        try
        {
            var part = reader.Level(0);
            if (reader.Left is { } left) throw new FormatException(left.Close ? "there is a \")\" without its \"(\"." : $"a sign is missing before \"{left.Text}\".");
            return (part with { Bracketed = false }, style == "" ? "words" : style, null);
        }
        catch (FormatException ex) { return (null, style == "" ? "words" : style, ex.Message); }
    }

    private sealed class Reader
    {
        // From the one that holds least to the one that holds most: "not" is read first, then "and", and so on.
        private static readonly LogicOp[][] Levels = { new[] { LogicOp.Same }, new[] { LogicOp.Implies }, new[] { LogicOp.Or, LogicOp.Nor }, new[] { LogicOp.Xor, LogicOp.Xnor }, new[] { LogicOp.And, LogicOp.Nand } };
        private readonly List<Token> _tokens;
        private readonly bool _joined;
        private int _at;
        private int _deep;

        public Reader(List<Token> tokens, bool joined) => (_tokens, _joined) = (tokens, joined);

        public Token? Left => _at < _tokens.Count ? _tokens[_at] : null;

        public LogicPart Level(int level)
        {
            if (level == Levels.Length) return One();
            if (++_deep > 400) throw new FormatException("has too many brackets in each other.");
            var args = new List<LogicPart> { Level(level + 1) };
            LogicOp? op = null;
            while (Left is { } t)
            {
                bool implied = _joined && level == Levels.Length - 1 && (t.Op is null && !t.Close || t is { Op: LogicOp.Not, After: false });
                if (!implied && (t.Op is not { } own || t.After || !Levels[level].Contains(own))) break;
                var next = implied ? LogicOp.And : t.Op!.Value;
                if (op is { } before && (before != next || next is not (LogicOp.And or LogicOp.Or or LogicOp.Xor)))
                    throw new FormatException($"\"{Named(before)}\" and then \"{Named(next)}\" can be read in two ways: put brackets round one of them.");
                op = next;
                if (!implied) _at++;
                args.Add(Level(level + 1));
            }
            _deep--;
            return op is { } made ? new LogicPart(made, "", args) : args[0];
        }

        private LogicPart One()
        {
            if (Left is not { } t) throw new FormatException(_at == 0 ? "is empty." : $"something is missing after \"{_tokens[_at - 1].Text}\".");
            if (++_deep > 400) throw new FormatException("has too many brackets in each other.");
            LogicPart made;
            if (t is { Op: LogicOp.Not, After: false })
            {
                _at++;
                made = new LogicPart(LogicOp.Not, "", new[] { One() });
            }
            else if (t.Open)
            {
                _at++;
                if (Left is { Close: true }) throw new FormatException("there is nothing in one of its brackets.");
                made = Level(0) with { Bracketed = true };
                if (Left is not { Close: true }) throw new FormatException(Left is { } wrong ? $"a sign is missing before \"{wrong.Text}\"." : "a \"(\" is not closed.");
                _at++;
            }
            else if (t.Op is not null || t.Close) throw new FormatException(_at == 0 ? $"something is missing before \"{t.Text}\"." : $"something is missing between \"{_tokens[_at - 1].Text}\" and \"{t.Text}\".");
            else
            {
                _at++;
                string name = t.Text;
                made = name is "0" or "1" || name.Equals("true", StringComparison.OrdinalIgnoreCase) || name.Equals("false", StringComparison.OrdinalIgnoreCase)
                    ? new LogicPart(LogicOp.Constant, name is "1" || name.Equals("true", StringComparison.OrdinalIgnoreCase) ? "1" : "0", Array.Empty<LogicPart>())
                    : char.IsDigit(name[0]) ? throw new FormatException($"\"{name}\" is not a name: a name starts with a letter, and only 0 and 1 are numbers here.")
                    : new LogicPart(LogicOp.Input, name, Array.Empty<LogicPart>());
            }
            while (Left is { After: true }) { _at++; made = new LogicPart(LogicOp.Not, "", new[] { made }); }
            _deep--;
            return made;
        }
    }

    public static string Named(LogicOp op) => op switch { LogicOp.Same => "iff", _ => op.ToString().ToLowerInvariant() };

    private static int Holds(LogicOp op) => op switch
    {
        LogicOp.Same => 0, LogicOp.Implies => 1, LogicOp.Or or LogicOp.Nor => 2, LogicOp.Xor or LogicOp.Xnor => 3, LogicOp.And or LogicOp.Nand => 4, LogicOp.Not => 5, _ => 6,
    };

    private static string Sign(LogicOp op, string style) => (style, op) switch
    {
        ("logic", LogicOp.And) => " ∧ ", ("logic", LogicOp.Or) => " ∨ ", ("logic" or "algebra", LogicOp.Xor) => " ⊕ ", ("logic" or "algebra", LogicOp.Xnor) => " ⊙ ", ("logic", LogicOp.Nand) => " ⊼ ", ("logic", LogicOp.Nor) => " ⊽ ",
        ("logic" or "algebra" or "code", LogicOp.Implies) => " → ", ("logic" or "algebra", LogicOp.Same) => " ↔ ",
        ("code", LogicOp.And) => " && ", ("code", LogicOp.Or) => " || ", ("code", LogicOp.Xor) => " ^ ", ("code", LogicOp.Same) => " == ",
        ("algebra", LogicOp.And) => " · ", ("algebra", LogicOp.Or) => " + ",
        _ => " " + Named(op) + " ",
    };

    /// <summary>The part in words or signs, with the brackets its author wrote and those it needs.</summary>
    public static string Write(LogicPart part, string style, bool inner = false)
    {
        string text;
        if (part.Leaf) text = part.Name;
        else if (part.Op == LogicOp.Not)
        {
            var of = part.Args[0];
            string said = Write(of, style, true);
            if (!of.Leaf && !said.StartsWith('(') && (of.Op != LogicOp.Not || style == "algebra")) said = $"({said})";
            text = style switch { "logic" => "¬" + said, "code" => "!" + said, "algebra" => said + "′", _ => "not " + said };
        }
        else
            text = string.Join(Sign(part.Op, style), part.Args.Select(a =>
            {
                string said = Write(a, style, true);
                return !a.Leaf && !(a.Bracketed && a.Op != LogicOp.Not) && Holds(a.Op) <= Holds(part.Op) ? $"({said})" : said;
            }));
        return inner && part.Bracketed && !part.Leaf && part.Op != LogicOp.Not ? $"({text})" : text;
    }

    /// <summary>The part said in words, whatever signs it was written with.</summary>
    public static string Said(LogicPart part) => Write(part, "words");
}

/// <summary>A truth table worked out: the inputs, every part once in the order it is worked out, and each row's values.</summary>
internal sealed class LogicTable
{
    public LogicTable(LogicPart first, LogicPart? second, bool trueFirst)
    {
        (First, Second) = (first, second);
        var all = second is null ? first.Inside() : first.Inside().Concat(second.Inside());
        Names = all.Where(p => p.Op == LogicOp.Input).Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // One letter each: in the order of the alphabet, as tables are written; names as they come.
        if (Names.All(n => n.Length == 1)) Names = Names.OrderBy(n => char.ToLowerInvariant(n[0])).ToList();
        Rows = 1 << Names.Count;
        TrueFirst = trueFirst;
        var seen = new HashSet<string>();
        Parts = all.Where(p => !p.Leaf && seen.Add(p.Key)).ToList();
        FirstParts = first.Inside().Where(p => !p.Leaf).Select(p => p.Key).ToHashSet();
    }

    public LogicPart First { get; }
    public LogicPart? Second { get; }
    public IReadOnlyList<string> Names { get; }
    public IReadOnlyList<LogicPart> Parts { get; }
    /// <summary>The parts the first of the two is made of.</summary>
    public IReadOnlySet<string> FirstParts { get; }
    public int Rows { get; }
    public bool TrueFirst { get; }

    /// <summary>An input's value in a row (from 0): the first input changes most slowly.</summary>
    public bool Input(int row, string name)
    {
        int place = Names.Count - 1 - Names.ToList().FindIndex(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
        return (row >> place & 1) == 1 != TrueFirst;
    }

    public bool Value(int row, LogicPart part) => part.At(name => Input(row, name));
    /// <summary>The rows (from 1) in which the expression is true.</summary>
    public IReadOnlyList<int> True => Enumerable.Range(0, Rows).Where(r => Value(r, First)).Select(r => r + 1).ToList();
    /// <summary>The rows (from 1) in which the two are not the same.</summary>
    public IReadOnlyList<int> Differ => Second is null ? Array.Empty<int>() : Enumerable.Range(0, Rows).Where(r => Value(r, First) != Value(r, Second)).Select(r => r + 1).ToList();
}

/// <summary>A gate, or the start of a wire, and where it stands (in units of its own; the middle of its body).</summary>
internal sealed class LogicSpot
{
    public required LogicPart Part { get; init; }
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; }
    public double H { get; set; }
    /// <summary>How many gates are between it and the inputs.</summary>
    public int Level { get; set; }
    public List<LogicSpot> From { get; } = new();
    /// <summary>The little circle that turns its value round.</summary>
    public bool Bubble => Part.Op is LogicOp.Not or LogicOp.Nand or LogicOp.Nor or LogicOp.Xnor or LogicOp.Same;
    /// <summary>Where its wire leaves it.</summary>
    public double Out => Part.Leaf ? X : X + W / 2 + (Bubble ? LogicCircuit.Ball : 0);

    /// <summary>Where the wire of its k-th input arrives, up and down.</summary>
    public double Pin(int k)
    {
        int n = From.Count;
        return Y + (k - (n - 1) / 2.0) * (n == 2 ? 40 : 30);
    }
}

/// <summary>
/// An expression as gates: each part a gate, right of what goes into it. Every input's use has a height of its own, in the
/// order they are written, so no wire crosses another except where an input is tapped.
/// </summary>
internal sealed class LogicCircuit
{
    public const double Ball = 17, Lane = 92, Step = 196, Rail = 48;

    public LogicCircuit(LogicPart root, IReadOnlyList<string> names, double top = 0)
    {
        int lane = 0;
        // An input that is used twice is a line down the side that the wires are taken from.
        Tapped = root.Inside().Where(p => p.Op == LogicOp.Input).GroupBy(p => p.Name.ToLowerInvariant()).Any(g => g.Count() > 1);
        Names = names.Where(n => root.Inside().Any(p => p.Op == LogicOp.Input && p.Name.Equals(n, StringComparison.OrdinalIgnoreCase))).ToList();
        double name = Names.Select(n => FigureKit.WidthOf(n, 30)).DefaultIfEmpty(20).Max();
        double each = Math.Max(Rail, name + 16);
        First = top + (Tapped ? 104 : 46);
        double left = Tapped ? each * Names.Count + 12 : name + 62;
        for (int i = 0; i < Names.Count; i++) RailX.Add((i + 0.5) * each);
        Root = Place(root);
        Height = First - top + (lane - 1) * Lane + 46;
        Width = Root.Out + 116;
        Top = top;

        LogicSpot Place(LogicPart part)
        {
            var spot = new LogicSpot { Part = part };
            Spots.Add(spot);
            if (part.Leaf)
            {
                spot.Y = First + lane++ * Lane;
                int rail = Tapped && part.Op == LogicOp.Input ? Names.ToList().FindIndex(n => n.Equals(part.Name, StringComparison.OrdinalIgnoreCase)) : -1;
                spot.X = rail >= 0 ? RailX[rail] : left - 6;
                return spot;
            }
            foreach (var arg in part.Args) spot.From.Add(Place(arg));
            spot.Level = 1 + spot.From.Max(f => f.Level);
            spot.Y = (spot.From[0].Y + spot.From[^1].Y) / 2;
            (spot.W, spot.H) = part.Op == LogicOp.Not ? (82, 72) : (106, Math.Max(82, spot.From.Count * 30 + 22));
            spot.X = left + 74 + (spot.Level - 1) * Step + spot.W / 2 + (part.Op == LogicOp.Not ? 12 : 0);
            return spot;
        }
    }

    public LogicSpot Root { get; }
    public List<LogicSpot> Spots { get; } = new();
    public IReadOnlyList<string> Names { get; }
    /// <summary>The inputs are lines down the left side, from which the wires are taken.</summary>
    public bool Tapped { get; }
    public List<double> RailX { get; } = new();
    public double First { get; }
    public double Top { get; }
    public double Width { get; }
    public double Height { get; }

    /// <summary>The way of the wire into a gate's k-th input, from where it starts.</summary>
    public IReadOnlyList<(double X, double Y)> Wire(LogicSpot gate, int k)
    {
        var from = gate.From[k];
        double pin = gate.Pin(k), end = gate.X - gate.W * (gate.Part.Op == LogicOp.Not ? 0.45 : 0.3);
        if (Math.Abs(from.Y - pin) < 0.5) return new[] { (from.Out, from.Y), (end, pin) };
        // Those further out turn later: then none crosses another.
        double turn = gate.X - gate.W / 2 - 22 - Math.Min(k, gate.From.Count - 1 - k) * 15;
        return new[] { (from.Out, from.Y), (turn, from.Y), (turn, pin), (end, pin) };
    }
}

/// <summary>The outlines of the gates, as they are usually drawn, on a grid as large as the gate.</summary>
internal static class LogicShapes
{
    private static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    public static string Body(LogicOp op, double w, double h) => op switch
    {
        LogicOp.Not => $"M0,0 L{N(w)},{N(h / 2)} L0,{N(h)} Z",
        LogicOp.And or LogicOp.Nand => $"M0,0 H{N(w / 2)} A{N(w / 2)},{N(h / 2)} 0 0 1 {N(w / 2)},{N(h)} H0 Z",
        _ => $"M0,0 H{N(w * 0.28)} Q{N(w * 0.76)},{N(h * 0.02)} {N(w)},{N(h / 2)} Q{N(w * 0.76)},{N(h * 0.98)} {N(w * 0.28)},{N(h)} H0 Q{N(w * 0.3)},{N(h / 2)} 0,0 Z",
    };

    /// <summary>The second curve at the back of "one or the other, not both".</summary>
    public static string Back(double w, double h) => $"M0,0 Q{N(w * 0.3)},{N(h / 2)} 0,{N(h)}";

    public static string Way(IReadOnlyList<(double X, double Y)> way)
    {
        var made = new StringBuilder();
        foreach (var (x, y) in way) made.Append(made.Length == 0 ? "M" : " L").Append(N(x)).Append(',').Append(N(y));
        return made.ToString();
    }
}
