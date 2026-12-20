using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>
/// A formula in one variable, as people write it: "x^2 - 3x + 2", "2(x + 1)", "sin(x)/x", "n log2(n)", "|x|", "x²".
/// The variable is x, n or t; numbers can stand before what they multiply. Read once, then worked out at any value.
/// Functions: sin, cos, tan, asin, acos, atan, sqrt, abs, ln (base e), log (base 10), log2 and lg (base 2), exp,
/// floor, ceil, round; constants pi (π) and e.
/// </summary>
public sealed class Formula
{
    private readonly Func<double, double> _at;

    private Formula(string text, Func<double, double> at, char variable)
    {
        Text = text;
        _at = at;
        Variable = variable;
    }

    /// <summary>The formula as written.</summary>
    public string Text { get; }

    /// <summary>The letter it is written in (x when it has none).</summary>
    public char Variable { get; }

    /// <summary>The formula's value at <paramref name="x"/>: NaN where it has none (the root of a negative number).</summary>
    public double At(double x) => _at(x);

    /// <summary>The slope at <paramref name="x"/>, from the values just either side.</summary>
    public double Slope(double x)
    {
        double h = Math.Max(1e-5, Math.Abs(x) * 1e-5);
        return (At(x + h) - At(x - h)) / (2 * h);
    }

    /// <summary>The area under the formula from <paramref name="a"/> to <paramref name="b"/> (below the axis counts as less), by Simpson's rule.</summary>
    public double Area(double a, double b, int parts = 400)
    {
        if (parts % 2 == 1) parts++;
        double h = (b - a) / parts, sum = At(a) + At(b);
        for (int i = 1; i < parts; i++) sum += At(a + i * h) * (i % 2 == 1 ? 4 : 2);
        return sum * h / 3;
    }

    private static readonly Dictionary<string, Func<double, double>> Functions = new(StringComparer.Ordinal)
    {
        ["sin"] = Math.Sin, ["cos"] = Math.Cos, ["tan"] = Math.Tan, ["asin"] = Math.Asin, ["acos"] = Math.Acos, ["atan"] = Math.Atan,
        ["sqrt"] = Math.Sqrt, ["abs"] = Math.Abs, ["ln"] = Math.Log, ["log"] = Math.Log10, ["log10"] = Math.Log10, ["log2"] = Math.Log2,
        ["lg"] = Math.Log2, ["exp"] = Math.Exp, ["floor"] = Math.Floor, ["ceil"] = Math.Ceiling, ["round"] = x => Math.Round(x, MidpointRounding.AwayFromZero),
    };

    /// <summary>Reads a formula; <paramref name="problem"/> says what could not be read, and where.</summary>
    public static bool TryParse(string? text, out Formula? formula, out string? problem)
    {
        formula = null;
        problem = null;
        if (string.IsNullOrWhiteSpace(text)) { problem = "the formula is empty."; return false; }
        try
        {
            var reader = new Reader(Tidy(text));
            var at = reader.Sum();
            if (!reader.Done) throw new FormatException($"\"{reader.Rest}\" could not be read");
            formula = new Formula(text, at, reader.Letter ?? 'x');
            return true;
        }
        catch (FormatException e)
        {
            problem = $"\"{text}\": {e.Message}.";
            return false;
        }
    }

    /// <summary>Signs written as people write them, made plain: × · ÷ − ² ³ π.</summary>
    private static string Tidy(string text)
    {
        var b = new StringBuilder(text.Length + 8);
        foreach (char c in text)
            b.Append(c switch
            {
                '×' or '·' or '⋅' => "*",
                '÷' => "/",
                '−' or '–' => "-",
                '²' => "^2",
                '³' => "^3",
                'π' => "pi",
                _ => c.ToString(),
            });
        return b.ToString();
    }

    /// <summary>Reads a formula from left to right: sums of products of powers, each read into a function of the variable.</summary>
    private sealed class Reader(string text)
    {
        private int _at;
        public char? Letter;

        public bool Done { get { Skip(); return _at >= text.Length; } }
        public string Rest => text[_at..].Trim();

        private void Skip() { while (_at < text.Length && char.IsWhiteSpace(text[_at])) _at++; }

        private char Peek() { Skip(); return _at < text.Length ? text[_at] : '\0'; }

        public Func<double, double> Sum()
        {
            var left = Product();
            while (Peek() is '+' or '-')
            {
                char op = text[_at++];
                var a = left;
                var b = Product();
                left = op == '+' ? x => a(x) + b(x) : x => a(x) - b(x);
            }
            return left;
        }

        private Func<double, double> Product()
        {
            var left = Signed();
            while (true)
            {
                char c = Peek();
                if (c is '*' or '/')
                {
                    _at++;
                    var a = left;
                    var b = Signed();
                    left = c == '*' ? x => a(x) * b(x) : x => a(x) / b(x);
                }
                // A number or letter written straight after another: "3x", "2(x + 1)", "x sin(x)".
                else if (char.IsLetterOrDigit(c) || c is '(' or '.')
                {
                    var a = left;
                    var b = Power();
                    left = x => a(x) * b(x);
                }
                else return left;
            }
        }

        private Func<double, double> Signed()
        {
            char c = Peek();
            if (c == '-') { _at++; var a = Signed(); return x => -a(x); }
            if (c == '+') { _at++; return Signed(); }
            return Power();
        }

        private Func<double, double> Power()
        {
            var a = Atom();
            if (Peek() != '^') return a;
            _at++;
            var b = Signed();   // right to left: 2^3^2 is 2^9; 2^-1 is a half
            return x => Math.Pow(a(x), b(x));
        }

        private Func<double, double> Atom()
        {
            char c = Peek();
            if (c == '\0') throw new FormatException("it ends too soon");
            if (c == '(')
            {
                _at++;
                var inner = Sum();
                if (Peek() != ')') throw new FormatException("a bracket is not closed");
                _at++;
                return inner;
            }
            if (c == '|')
            {
                _at++;
                var inner = Sum();
                if (Peek() != '|') throw new FormatException("a | is not closed");
                _at++;
                return x => Math.Abs(inner(x));
            }
            if (char.IsDigit(c) || c == '.')
            {
                int start = _at;
                while (_at < text.Length && (char.IsDigit(text[_at]) || text[_at] == '.')) _at++;
                if (!double.TryParse(text[start.._at], NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                    throw new FormatException($"\"{text[start.._at]}\" is not a number");
                return _ => v;
            }
            if (char.IsLetter(c))
            {
                int start = _at;
                while (_at < text.Length && (char.IsLetterOrDigit(text[_at]) || text[_at] == '_')) _at++;
                string name = text[start.._at];
                if (Functions.TryGetValue(name, out var f))
                {
                    // "sin(x)", or "log n" with no brackets: the function takes what comes next.
                    var arg = Power();
                    return x => f(arg(x));
                }
                if (name == "pi") return _ => Math.PI;
                if (name == "e") return _ => Math.E;
                if (name.Length == 1 && name[0] is 'x' or 'n' or 't')
                {
                    if (Letter is { } used && used != name[0]) throw new FormatException($"it uses both {used} and {name}: a formula here has one letter");
                    Letter = name[0];
                    return x => x;
                }
                throw new FormatException($"\"{name}\" is not a name it knows: the letter is x, n or t, and a product is written with a space or *, as in \"n log(n)\"");
            }
            throw new FormatException($"\"{c}\" could not be read");
        }
    }
}
