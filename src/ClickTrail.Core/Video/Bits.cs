using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Serialization;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>A bits scene: a number as bits, hexadecimal and decimal, or letters and their codes.</summary>
    public Bits? Bits { get; set; }
}

public sealed class Bits
{
    /// <summary>How many bits are shown: 4, 8, 12, 16, 24 or 32.</summary>
    public int Width { get; set; } = 8;
    /// <summary>The number it starts with: 13, "0b1101", "0x2F" or "-5".</summary>
    [JsonConverter(typeof(TextConverter))] public string Value { get; set; } = "0";
    /// <summary>The decimal number is read with a sign (two's complement): 11111011 is −5.</summary>
    public bool Signed { get; set; }
    public List<BitStep> Steps { get; set; } = new();
    /// <summary>Letters instead of a number: each with its number, its bytes and their bits, in any script (at most 7).</summary>
    public string? Text { get; set; }
}

/// <summary>One change of the number.</summary>
public sealed class BitStep
{
    public Moment? At { get; set; }
    /// <summary>It becomes this.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Value { get; set; }
    /// <summary>One bit flips (0 is the last, worth 1).</summary>
    public int? Flip { get; set; }
    /// <summary>Added to it (a number below 0 takes away).</summary>
    [JsonConverter(typeof(TextConverter))] public string? Add { get; set; }
    /// <summary>Worked out bit by bit with another number.</summary>
    [JsonConverter(typeof(TextConverter))] public string? And { get; set; }
    [JsonConverter(typeof(TextConverter))] public string? Or { get; set; }
    [JsonConverter(typeof(TextConverter))] public string? Xor { get; set; }
    public bool Not { get; set; }
    /// <summary>Every bit moves this many places.</summary>
    public int? Left { get; set; }
    public int? Right { get; set; }
    public string? Note { get; set; }
}

/// <summary>Bits scenes: the numbers a computer keeps, bit by bit.</summary>
public sealed class BitsFamily : SceneFamily<Bits>
{
    public override SceneKind Kind => SceneKind.Bits;
    public override string Summary => N("a number in binary, hexadecimal and decimal as its bits flip, bitwise working, and the codes of letters");
    public override string Example => """{ "width": 8, "value": 13, "steps": [{ "flip": 1 }] }""";
    public override string Guide => """
        bits { width (4, 8, 12, 16, 24 or 32), value (13, "0b1101", "0x2F", "-5"), signed (true: read with a sign), steps [{ at, one of value,
        flip (a bit; 0 is the last), add, and, or, xor (worked bit by bit with that number), not: true, left, right (places), and note }] }.
        The bits stand in a row with what each is worth over them, every four with their hexadecimal digit, and the decimal
        number as the sum of the bits that are on. Step N comes with sentence N + 1. Keep to 8 bits unless more are needed.
        For letters: bits { text: "Aé₹" }: each letter with its number, its bytes and their bits, one with each sentence after the
        first; any script and emoji work; 7 letters at most.
        """;

    protected override Bits? In(Scene s) => s.Bits;

    protected override IEnumerable<string?> Words(Bits b) => b.Steps.Select(s => s.Note);

    /// <summary>A number as it is written, or null.</summary>
    internal static BigInteger? Read(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string t = text.Trim().Replace("_", "").Replace(" ", "");
        bool minus = t.StartsWith('-');
        if (minus) t = t[1..];
        BigInteger? value = null;
        if (t.StartsWith("0b", StringComparison.OrdinalIgnoreCase))
        {
            if (t.Length > 2 && t.Length <= 66 && t[2..].All(c => c is '0' or '1')) value = t[2..].Aggregate(BigInteger.Zero, (v, c) => v * 2 + (c - '0'));
        }
        else if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (t.Length > 2 && t.Length <= 18 && t[2..].All(Uri.IsHexDigit)) value = BigInteger.Parse("0" + t[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }
        else if (t.Length is > 0 and <= 20 && t.All(char.IsAsciiDigit)) value = BigInteger.Parse(t, CultureInfo.InvariantCulture);
        return value is { } v2 && minus ? -v2 : value;
    }

    /// <summary>The bits that keep a number: a number below 0 as two's complement; null when it does not fit.</summary>
    internal static ulong? Keep(BigInteger value, int width)
    {
        var most = BigInteger.One << width;
        if (value < -(most / 2) || value >= most) return null;
        return (ulong)(value < 0 ? value + most : value);
    }

    private static readonly int[] Widths = { 4, 8, 12, 16, 24, 32 };

    protected override IEnumerable<string> Problems(Bits b, Scene s)
    {
        if (b.Text is { } text)
        {
            int letters = Letters(text).Count;
            if (letters is 0 or > 7) yield return "\"bits\": \"text\" holds 1 to 7 letters.";
            yield break;
        }
        if (!Widths.Contains(b.Width)) { yield return $"\"bits\": \"width\" must be one of {string.Join(", ", Widths)}."; yield break; }
        string? Wrong(string? value, string what) =>
            value is null ? null
            : Read(value) is not { } number ? $"\"bits\": {what} \"{value}\" is not a number (write 13, \"0b1101\" or \"0x2F\")."
            : Keep(number, b.Width) is null ? $"\"bits\": {what} {value} does not fit in {b.Width} bits." : null;
        if (Wrong(b.Value, "\"value\"") is { } first) yield return first;
        for (int k = 0; k < b.Steps.Count; k++)
        {
            var step = b.Steps[k];
            string which = $"step {k + 1}'s";
            int things = new[] { step.Value is not null, step.Flip is not null, step.Add is not null, step.And is not null, step.Or is not null, step.Xor is not null, step.Not, step.Left is not null, step.Right is not null }.Count(x => x);
            if (things > 1 || things == 0 && step.Note is null) yield return $"\"bits\": step {k + 1} does one thing: value, flip, add, and, or, xor, not, left or right.";
            foreach (var (value, name) in new[] { (step.Value, "\"value\""), (step.And, "\"and\""), (step.Or, "\"or\""), (step.Xor, "\"xor\"") })
                if (Wrong(value, which + " " + name) is { } wrong) yield return wrong;
            if (step.Add is { } add && Read(add) is null) yield return $"\"bits\": {which} \"add\" \"{add}\" is not a number.";
            if (step.Flip is { } flip && (flip < 0 || flip >= b.Width)) yield return $"\"bits\": {which} \"flip\" is a bit from 0 (the last) to {b.Width - 1}.";
            if (step.Left is { } left && (left < 1 || left > b.Width) || step.Right is { } right && (right < 1 || right > b.Width)) yield return $"\"bits\": {which} shift must be 1 to {b.Width} places.";
        }
    }

    // ------------------------------------------------------------------ letters

    /// <summary>The letters a reader sees: an accent or a skin tone stays with the letter it belongs to.</summary>
    internal static IReadOnlyList<string> Letters(string text)
    {
        var made = new List<string>();
        var walk = StringInfo.GetTextElementEnumerator(text);
        while (walk.MoveNext()) if (!string.IsNullOrWhiteSpace(walk.GetTextElement())) made.Add(walk.GetTextElement());
        return made;
    }

    private static ScenePlan PlanLetters(string text, PlanInput input)
    {
        var letters = Letters(text);
        var sheet = new FigureSheet(1400, 110 + letters.Count * 104);
        var at = input.Steps(new Moment?[letters.Count], null, 1, 0.6, 1.0);
        double high = 104, top = 86;
        const double letterX = 90, numberX = 310, bytesX = 590, bitsX = 1075;
        foreach (var (x, head) in new[] { (letterX, "Letter"), (numberX, "Number"), (bytesX, "Bytes (UTF-8)"), (bitsX, "Bits") })
        {
            var h = sheet.Label(x, 40, 420, head, 26, "soft", "center", "semibold");
            h.Name = "heading " + head;
        }
        sheet.Line(10, 74, 1390, 74, "line", 2);
        for (int i = 0; i < letters.Count; i++)
        {
            double y = top + (i + 0.5) * high, t = at[i];
            var one = letters[i];
            var points = one.EnumerateRunes().ToList();
            var bytes = Encoding.UTF8.GetBytes(one);
            var letter = sheet.Label(letterX, y, 180, one, 62);
            letter.Name = "letter " + (i + 1);
            letter.Show(t, "pop");
            string number = points.Count == 1 ? points[0].Value.ToString(CultureInfo.InvariantCulture) : string.Join(" + ", points.Select(p => p.Value.ToString(CultureInfo.InvariantCulture)));
            var decimalOne = sheet.Label(numberX, y - 16, 270, number, 36, "ink", "center", "code");
            decimalOne.Name = "number " + (i + 1);
            decimalOne.Show(t + 0.35);
            sheet.Label(numberX, y + 24, 270, string.Join(" ", points.Select(p => $"U+{p.Value:X4}")), 22, "soft", "center", "code").Show(t + 0.35);
            // A byte that starts a letter and those that carry on have their own colours, as their first bits do.
            double wide = Math.Min(66, 270.0 / bytes.Length), left = bytesX - wide * bytes.Length / 2;
            double bitWide = Math.Min(156, 620.0 / bytes.Length), bitLeft = bitsX - bitWide * bytes.Length / 2;
            for (int k = 0; k < bytes.Length; k++)
            {
                bool carries = (bytes[k] & 0xC0) == 0x80, alone = bytes[k] < 0x80;
                string colour = alone ? "good" : carries ? "info" : "accent";
                var hex = sheet.Box(left + wide * (k + 0.5), y, wide - 6, 50, bytes[k].ToString("X2", CultureInfo.InvariantCulture), colour + "-soft", colour, "ink", Math.Min(26, wide * 0.42));
                (hex.Font, hex.Pad, hex.Name) = ("code", 3, $"byte {i + 1},{k + 1}");
                hex.Show(t + 0.6 + k * 0.12, "pop", 0.3);
                string bits = Convert.ToString(bytes[k], 2).PadLeft(8, '0');
                int fixedOnes = alone ? 1 : carries ? 2 : bits.TakeWhile(c => c == '1').Count() + 1;
                var row = sheet.Box(bitLeft + bitWide * (k + 0.5), y, bitWide - 8, 46, $"*{bits[..fixedOnes]}*{bits[fixedOnes..]}", "panel", "line", "ink", Math.Min(26, (bitWide - 14) / 8 / FigureKit.CodeLetter));
                (row.Font, row.Marks, row.Pad, row.Name) = ("code", true, 3, $"bits {i + 1},{k + 1}");
                row.Show(t + 0.75 + k * 0.12, "fade", 0.3);
            }
        }
        double end = at[^1] + 1.2 + Encoding.UTF8.GetByteCount(letters[^1]) * 0.12;
        return new FigurePlan(sheet) { Steps = at, End = end };
    }

    // ------------------------------------------------------------------ numbers

    protected override ScenePlan Plan(Bits b, Scene s, PlanInput input) => b.Text is { Length: > 0 } text ? PlanLetters(text, input) : PlanNumber(b, input);

    private const double FlipSeconds = 0.35;

    private static double Takes(BitStep s, int width) =>
        s.And is not null || s.Or is not null || s.Xor is not null ? 0.7 + width * Column(width) + 1.3 : s.Not ? 0.5 + width * 0.05 : s.Left is not null || s.Right is not null ? 1.0 : 0.7;

    private static double Column(int width) => Math.Min(0.34, 2.8 / width);

    private static ScenePlan PlanNumber(Bits b, PlanInput input)
    {
        int n = b.Width;
        bool works = b.Steps.Any(x => x.And is not null || x.Or is not null || x.Xor is not null);
        // Eight bits stand large; with more of them each is smaller, so that they all stay in one row.
        double side = Math.Min(112, 1400.0 / n), gap = Math.Min(10, side * 0.1), wide = Math.Max(1060, n * side + 260), left = (wide - n * side) / 2;
        double rowY = 40 + side / 2, digitY = rowY + side / 2 + 74, secondY = rowY + side + 26, resultY = secondY + side + 40;
        double sumY = works ? resultY + side / 2 + 60 : digitY + 100, noteY = sumY + 84;
        var sheet = new FigureSheet(wide, noteY + 50);
        double X(int bit) => left + (n - 1 - bit + 0.5) * side;

        ulong value = Keep(Read(b.Value) ?? 0, n) ?? 0, mask = n == 64 ? ulong.MaxValue : (1UL << n) - 1;
        var steps = input.Steps(b.Steps.Select(x => x.At).ToList(), b.Steps.Select(x => Takes(x, n)).ToList());
        var bitText = new Figure[n];
        for (int bit = 0; bit < n; bit++)
        {
            string worth = bit < 10 || n <= 12 ? (1L << bit).ToString(CultureInfo.InvariantCulture) : "";
            if (b.Signed && bit == n - 1) worth = "−" + (1L << bit).ToString(CultureInfo.InvariantCulture);
            if (worth.Length > 0) sheet.Label(X(bit), rowY - side / 2 - 28, side - 2, worth, Math.Min(24, side * 0.34), "soft", "center", "code");
        }
        Figure Cell(int bit, double y, bool on, string name)
        {
            var f = sheet.Box(X(bit), y, side - gap, side - gap, on ? "1" : "0", on ? "accent-soft" : "panel", on ? "accent" : "line", on ? "ink" : "soft", side * 0.5);
            (f.Font, f.Pad, f.Corner, f.Name) = ("code", 2, Math.Min(12, side * 0.14), name);
            return f;
        }
        for (int bit = 0; bit < n; bit++) bitText[bit] = Cell(bit, rowY, (value >> bit & 1) == 1, "bit " + bit);

        // Every four bits and their hexadecimal digit.
        var digits = new Figure[(n + 3) / 4];
        for (int d = 0; d < digits.Length; d++)
        {
            double from = X(d * 4 + 3) - side / 2 + gap, to = X(d * 4) + side / 2 - gap, middle = (from + to) / 2;
            var brace = sheet.Lines(FormattableString.Invariant($"M{from:0.#},{digitY - 52} V{digitY - 40} H{to:0.#} V{digitY - 52} M{middle:0.#},{digitY - 40} V{digitY - 28}"), "line", "none", 2);
            brace.Name = "brace " + d;
            digits[d] = sheet.Label(middle, digitY, Math.Max(60, side * 3), Digit(value, d), 44, "info", "center", "code");
            digits[d].Name = "digit " + d;
        }
        sheet.Label(left - 24, digitY, 100, "hex", 26, "soft", "right").Name = "brace name";
        var sum = sheet.Label(wide / 2, sumY, wide - 40, Sum(value, n, b.Signed), 42, "ink", "center", "regular");
        (sum.Marks, sum.Name) = (true, "sum");
        var note = sheet.Label(wide / 2, noteY, wide - 40, "", 32, "soft", "center", "regular", 2);
        note.Name = "note";

        void Become(ulong next, double at, Func<int, double>? when = null)
        {
            for (int bit = 0; bit < n; bit++)
            {
                bool was = (value >> bit & 1) == 1, on = (next >> bit & 1) == 1;
                if (was == on) continue;
                double t = when?.Invoke(bit) ?? at;
                bitText[bit].Say(t, on ? "1" : "0", 0.18).Paint(t, on ? "accent-soft" : "panel", on ? "accent" : "line", on ? "ink" : "soft", seconds: FlipSeconds).Pulse(t, 1.16);
            }
            double done = when is null ? at : Enumerable.Range(0, n).Max(when);
            for (int d = 0; d < digits.Length; d++)
                if (Digit(value, d) != Digit(next, d)) digits[d].Say(done + 0.15, Digit(next, d)).Pulse(done + 0.15, 1.2);
            sum.Say(done + 0.2, Sum(next, n, b.Signed));
            value = next;
        }

        double end = 0.8;
        for (int k = 0; k < b.Steps.Count; k++)
        {
            var step = b.Steps[k];
            double t = steps[k];
            if (step.Note is { } words) note.Say(t, words);
            end = Math.Max(end, t + Takes(step, n));
            if (step.Value is { } set) Become(Keep(Read(set) ?? 0, n) ?? 0, t);
            else if (step.Flip is { } flip) Become(value ^ 1UL << flip, t);
            else if (step.Add is { } add) Become((ulong)(((BigInteger)value + (Read(add) ?? 0)) % (mask + (BigInteger)1) + mask + 1) & mask, t);
            else if (step.Not) Become(~value & mask, t, bit => t + (n - 1 - bit) * 0.05);
            else if (step.Left is not null || step.Right is not null)
            {
                int by = step.Left ?? -step.Right!.Value;
                var moved = new Figure[n];
                for (int bit = 0; bit < n; bit++)
                {
                    int to = bit + by;
                    bitText[bit].Move(t, X(to), seconds: 0.7);
                    if (to >= 0 && to < n) moved[to] = bitText[bit]; else bitText[bit].Hide(t + 0.35, 0.3);
                }
                // What comes in is 0; with a sign, a shift to the right brings in the sign.
                bool sign = b.Signed && by < 0 && (value >> (n - 1) & 1) == 1;
                for (int bit = 0; bit < n; bit++)
                    if (moved[bit] is null)
                    {
                        moved[bit] = Cell(bit, rowY, sign, $"bit {bit} (new {k + 1})");
                        moved[bit].Show(t + 0.4, by > 0 ? "right" : "left");
                    }
                bitText = moved;
                ulong next = by > 0 ? by >= n ? 0 : value << by & mask : -by >= n ? (sign ? mask : 0) : value >> -by | (sign ? mask & ~(mask >> -by) : 0);
                for (int d = 0; d < digits.Length; d++)
                    if (Digit(value, d) != Digit(next, d)) digits[d].Say(t + 0.75, Digit(next, d)).Pulse(t + 0.75, 1.2);
                sum.Say(t + 0.8, Sum(next, n, b.Signed));
                value = next;
            }
            else if ((step.And ?? step.Or ?? step.Xor) is { } given)
            {
                // The other number under this one, a line, and the answer one column after another from the right.
                ulong other = Keep(Read(given) ?? 0, n) ?? 0;
                string name = step.And is not null ? "AND" : step.Or is not null ? "OR" : "XOR";
                ulong answer = step.And is not null ? value & other : step.Or is not null ? value | other : value ^ other;
                double column = Column(n), first = t + 0.7, last = first + n * column, clear = last + 0.7;
                foreach (var d in digits.Concat(sheet.Figures.Where(f => f.Name.StartsWith("brace ", StringComparison.Ordinal)))) d.Fade(t, 0, 0.2).Fade(clear + 0.4, 1, 0.3);
                sum.Fade(t, 0, 0.2);
                var gate = sheet.Label(left - 20, secondY, 160, name, 34, "accent", "right", "bold");
                gate.Show(t).Hide(clear);
                var rule = sheet.Line(left - 10, (secondY + resultY) / 2, left + n * side + 10, (secondY + resultY) / 2, "ink", 3);
                rule.Show(t + 0.3, "draw", 0.4).Hide(clear);
                var light = sheet.Box(X(0), (rowY + resultY) / 2, side, resultY - rowY + side + 8, "", "accent", "none");
                (light.Opacity, light.Layer, light.Name) = (0.16, -1, "column");
                light.Show(first - 0.1, "fade", 0.15).Hide(last);
                for (int bit = 0; bit < n; bit++)
                {
                    bool on = (other >> bit & 1) == 1, made = (answer >> bit & 1) == 1;
                    double when = first + bit * column;
                    Cell(bit, secondY, on, $"other {bit}").Show(t + 0.1 + (n - 1 - bit) * 0.02, "rise").Hide(clear);
                    if (bit > 0) light.Move(when - column * 0.4, X(bit), seconds: column * 0.4);
                    var result = Cell(bit, resultY, made, $"answer {bit}");
                    result.Show(when, "pop", Math.Min(0.3, column)).Move(clear, y: rowY, seconds: 0.6);
                    bitText[bit].Hide(clear, 0.25);
                    bitText[bit] = result;
                }
                for (int d = 0; d < digits.Length; d++) digits[d].Say(clear, Digit(answer, d));
                sum.Say(clear, Sum(answer, n, b.Signed)).Fade(clear + 0.4, 1, 0.3);
                value = answer;
                end = Math.Max(end, clear + 0.9);
            }
        }
        return new FigurePlan(sheet) { Steps = steps, End = end };
    }

    private static string Digit(ulong value, int place) => (value >> (place * 4) & 0xF).ToString("X", CultureInfo.InvariantCulture);

    /// <summary>The number as the sum of its bits: "8 + 4 + 1 = 13".</summary>
    internal static string Sum(ulong value, int width, bool signed)
    {
        var on = Enumerable.Range(0, width).Where(i => (value >> i & 1) == 1).OrderDescending().ToList();
        bool below = signed && on.Count > 0 && on[0] == width - 1;
        long all = on.Sum(i => below && i == width - 1 ? -(1L << i) : 1L << i);
        string number = (all < 0 ? "−" : "") + Math.Abs(all).ToString(CultureInfo.InvariantCulture);
        if (on.Count is 0 or 1 || on.Count > 8) return $"*{number}*";
        return string.Join(" + ", on.Select(i => (below && i == width - 1 ? "−" : "") + (1L << i).ToString(CultureInfo.InvariantCulture))) + $" = *{number}*";
    }
}
