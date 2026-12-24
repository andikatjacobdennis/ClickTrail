using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>One shape of a laid-out formula, placed with x from its left edge and y from its baseline (down is positive).</summary>
internal sealed class MathInk
{
    public required Geometry Shape { get; init; }
    /// <summary>Drawn with a pen <see cref="Thickness"/> wide (rules, brackets, accents) instead of filled (letters).</summary>
    public bool Stroke { get; init; }
    public double Thickness { get; init; }
    /// <summary>The colour the formula gives it (\color), or null for the scene's text colour.</summary>
    public Color? Colour { get; init; }
    /// <summary>The named parts (\class) it is in, outermost first.</summary>
    public string[] Names { get; init; } = Array.Empty<string>();
    /// <summary>Which term of the line it belongs to (its place in the line, for marking what changed).</summary>
    public int Item { get; init; }
    /// <summary>The line through a crossed-out part (\cancel), drawn in the crossing-out colour.</summary>
    public bool Cancel { get; init; }
}

/// <summary>A formula laid out as shapes: sharp at any size, each shape knowing its part and term.</summary>
internal sealed class MathPicture
{
    public required double Width { get; init; }
    public required double Ascent { get; init; }
    public required double Descent { get; init; }
    public required IReadOnlyList<MathInk> Ink { get; init; }
    /// <summary>Where the first relation sign (=, &lt;, ≤, →…) of the line starts, for lining lines up; null when it has none.</summary>
    public double? RelationX { get; init; }
    /// <summary>The bounds of each named part.</summary>
    public required IReadOnlyDictionary<string, Rect> Parts { get; init; }
    /// <summary>The bounds of each term of the line, and its text, for finding what changed from the line before.</summary>
    public required IReadOnlyList<(Rect Box, string Key)> Items { get; init; }
}

/// <summary>
/// Lays out formulae as printed maths does: italic letters and upright numbers from the maths font, the spacing
/// around signs and relations, smaller powers and indexes, fractions on the maths axis, roots, big operators with
/// their limits, brackets that grow with their contents, matrices, accents, colours and crossed-out parts.
/// </summary>
internal static class MathLayout
{
    // The maths font (with its maths letters, Greek and symbols), and the fonts tried when a character is not in it.
    private static readonly FontFamily MathFont = new("Cambria Math, Segoe UI Symbol, Times New Roman");
    private static readonly FontFamily Words = new("Segoe UI");
    private static readonly ConcurrentDictionary<(string, string, bool, double), (Geometry Shape, double Width, double Top, double Bottom)> Glyphs = new();

    private enum Style { Display, Text, Script, ScriptScript }

    private sealed record Ctx(double Em, Style Style, Color? Colour, bool Bold, string[] Names, int Item, bool Cramped = false)
    {
        public double Size => Em * Style switch { Style.Script => 0.7, Style.ScriptScript => 0.52, _ => 1 };
        public bool Small => Style is Style.Script or Style.ScriptScript;
        public Ctx Sup() => this with { Style = Style is Style.Display or Style.Text ? Style.Script : Style.ScriptScript };
        public Ctx Sub() => Sup() with { Cramped = true };
        public Ctx Fraction() => this with { Style = Style switch { Style.Display => Style.Text, Style.Text => Style.Script, _ => Style.ScriptScript } };
    }

    private sealed class Box
    {
        public double W, A, D;
        public MathClass? Class = MathClass.Ordinary;   // null: a space, which takes no part in the spacing rules
        public bool Simple;                              // one letter or digit: powers sit at a fixed height on it
        public double Slant;                             // italic correction: how far a power moves right
        public double Kern;                              // how far an index moves left (under an integral sign)
        public readonly List<(MathInk Ink, Vector At)> Ink = new();
        public void Put(Box child, double x, double y)
        {
            foreach (var (ink, at) in child.Ink) Ink.Add((ink, at + new Vector(x, y)));
        }
    }

    /// <summary>Lays out <paramref name="row"/> with letters <paramref name="em"/> pixels high, as a formula on its own line, or smaller for one in a line of words.</summary>
    public static MathPicture Build(MathRow row, double em, bool inLine = false)
    {
        var c = new Ctx(em, inLine ? Style.Text : Style.Display, null, false, Array.Empty<string>(), 0);
        var items = new List<(Box Box, MathNode Node)>();
        for (int k = 0; k < row.Items.Count; k++) items.Add((Node(row.Items[k], c with { Item = k }), row.Items[k]));
        var (box, places) = Row(items.Select(i => i.Box).ToList(), c);

        double? relation = null;
        var terms = new List<(Rect, string)>();
        for (int k = 0; k < items.Count; k++)
        {
            var b = items[k].Box;
            if (relation is null && b.Class == MathClass.Relation) relation = places[k];
            terms.Add((new Rect(places[k], -b.A, Math.Max(b.W, 0.01), Math.Max(b.A + b.D, 0.01)), MathNotation.Plain(items[k].Node)));
        }
        var ink = new List<MathInk>(box.Ink.Count);
        var parts = new Dictionary<string, Rect>(StringComparer.Ordinal);
        foreach (var (shape, at) in box.Ink)
        {
            // Placed by a translation after any turn the shape already has (a closing bracket is an opening one turned round).
            var g = shape.Shape.Clone();
            var move = new TranslateTransform(at.X, at.Y);
            g.Transform = shape.Shape.Transform is { } own && !own.Value.IsIdentity ? new TransformGroup { Children = { own, move } } : move;
            g.Freeze();
            var placed = new MathInk { Shape = g, Stroke = shape.Stroke, Thickness = shape.Thickness, Colour = shape.Colour, Names = shape.Names, Item = shape.Item, Cancel = shape.Cancel };
            ink.Add(placed);
            var bounds = shape.Stroke ? g.GetRenderBounds(new Pen(Brushes.Black, shape.Thickness)) : g.Bounds;
            if (bounds.IsEmpty) continue;
            foreach (var name in shape.Names) parts[name] = parts.TryGetValue(name, out var known) ? Rect.Union(known, bounds) : bounds;
        }
        return new MathPicture { Width = box.W, Ascent = box.A, Descent = box.D, Ink = ink, RelationX = relation, Parts = parts, Items = terms };
    }

    // ------------------------------------------------------------------------------------------------ rows and spacing

    // Space between two neighbours by their kinds, in eighteenths of an em: positive always, negative only in full-size
    // maths (not in powers and indexes), as printed maths spaces them.
    private static readonly int[,] Spacing =
    {
        //            Ord  Op  Bin  Rel Open Close Punct Inner
        /* Ord   */ { 0,   3,  -4,  -5,  0,   0,    0,   -3 },
        /* Op    */ { 3,   3,   0,  -5,  0,   0,    0,   -3 },
        /* Bin   */ { -4, -4,   0,   0, -4,   0,    0,   -4 },
        /* Rel   */ { -5, -5,   0,   0, -5,   0,    0,   -5 },
        /* Open  */ { 0,   0,   0,   0,  0,   0,    0,    0 },
        /* Close */ { 0,   3,  -4,  -5,  0,   0,    0,   -3 },
        /* Punct */ { -3, -3,   0,  -3, -3,  -3,   -3,   -3 },
        /* Inner */ { -3,  3,  -4,  -5, -3,   0,   -3,   -3 },
    };

    private static (Box Box, List<double> Places) Row(List<Box> boxes, Ctx c)
    {
        // A sign between two parts with nothing before it (a minus at the start, after "=" or "(") is a sign of the
        // number after it, not between two parts: it takes no space.
        MathClass? before = null;
        for (int k = 0; k < boxes.Count; k++)
        {
            var b = boxes[k];
            if (b.Class is null) continue;
            if (b.Class == MathClass.Binary && before is null or MathClass.Binary or MathClass.Operator or MathClass.Relation or MathClass.Open or MathClass.Punctuation)
                b.Class = MathClass.Ordinary;
            if (b.Class is MathClass.Relation or MathClass.Close or MathClass.Punctuation)
            {
                int j = k - 1;
                while (j >= 0 && boxes[j].Class is null) j--;
                if (j >= 0 && boxes[j].Class == MathClass.Binary) boxes[j].Class = MathClass.Ordinary;
            }
            before = b.Class;
        }
        if (boxes.LastOrDefault(b => b.Class is not null) is { Class: MathClass.Binary } last) last.Class = MathClass.Ordinary;

        var row = new Box();
        var places = new List<double>(boxes.Count);
        double x = 0;
        MathClass? previous = null;
        foreach (var b in boxes)
        {
            if (b.Class is { } now && previous is { } was)
            {
                int space = Spacing[(int)was, (int)now];
                if (space > 0 || space < 0 && !c.Small) x += Math.Abs(space) / 18.0 * c.Size;
            }
            places.Add(x);
            row.Put(b, x, 0);
            x += b.W;
            row.A = Math.Max(row.A, b.A);
            row.D = Math.Max(row.D, b.D);
            if (b.Class is not null) previous = b.Class;
        }
        row.W = x;
        if (boxes.Count == 1) { row.Simple = boxes[0].Simple; row.Slant = boxes[0].Slant; }
        return (row, places);
    }

    // ------------------------------------------------------------------------------------------------ parts

    private static Box Node(MathNode n, Ctx c) => n switch
    {
        MathRow r => Group(r, c),
        MathSymbol s => Symbol(s, c),
        MathText t => Glyph(t.Text, c, Words, t.Bold || c.Bold),
        MathSpace sp => new Box { W = sp.Ems * c.Size, Class = null },
        MathScripts s => Scripts(Node(s.Base, c), s.Sup, s.Sub, c, s.Base),
        MathFraction f => Fraction(f, c),
        MathRoot r => Root(r, c),
        MathBigOperator o => BigOperator(o, c),
        MathFenced f => Fenced(f, c),
        MathMatrix m => Matrix(m, c),
        MathAccent a => Accent(a, c),
        MathStyled st => Styled(st, c),
        _ => new Box(),
    };

    private static Box Group(MathRow r, Ctx c)
    {
        var (box, _) = Row(r.Items.Select(i => Node(i, c)).ToList(), c);
        box.Class = MathClass.Ordinary;
        return box;
    }

    private static Box Symbol(MathSymbol s, Ctx c)
    {
        string text = s.Function ? s.Text : c.Bold ? BoldLetters(s.Text, s.Italic) : s.Italic ? ItalicLetters(s.Text) : s.Text;
        var box = Glyph(text, c, MathFont, false);
        box.Class = s.Class;
        box.Simple = !s.Function && text.Length <= 2;
        if (s.Italic) box.Slant = 0.03 * c.Size;
        return box;
    }

    /// <summary>Letters as maths italic (𝑥, 𝛼), the way the maths font draws variables.</summary>
    private static string ItalicLetters(string text)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char ch in text)
        {
            int code = ch switch
            {
                'h' => 0x210E,
                >= 'a' and <= 'z' => 0x1D44E + (ch - 'a'),
                >= 'A' and <= 'Z' => 0x1D434 + (ch - 'A'),
                >= 'α' and <= 'ω' => 0x1D6FC + (ch - 'α'),
                'ϵ' => 0x1D716, 'ϑ' => 0x1D717, 'ϕ' => 0x1D719, 'ϱ' => 0x1D71A, 'ϖ' => 0x1D71B,
                _ => ch,
            };
            sb.Append(code > 0xFFFF ? char.ConvertFromUtf32(code) : ((char)code).ToString());
        }
        return sb.ToString();
    }

    /// <summary>Letters and digits as maths bold (𝐱, 𝟏), upright or italic.</summary>
    private static string BoldLetters(string text, bool italic)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char ch in text)
        {
            int code = ch switch
            {
                >= 'a' and <= 'z' => (italic ? 0x1D482 : 0x1D41A) + (ch - 'a'),
                >= 'A' and <= 'Z' => (italic ? 0x1D468 : 0x1D400) + (ch - 'A'),
                >= '0' and <= '9' => 0x1D7CE + (ch - '0'),
                >= 'α' and <= 'ω' => (italic ? 0x1D736 : 0x1D6C2) + (ch - 'α'),
                _ => ch,
            };
            sb.Append(code > 0xFFFF ? char.ConvertFromUtf32(code) : ((char)code).ToString());
        }
        return sb.ToString();
    }

    private static Box Glyph(string text, Ctx c, FontFamily family, bool bold, double scale = 1)
    {
        double size = Math.Round(c.Size * scale, 2);
        var (shape, width, top, bottom) = Glyphs.GetOrAdd((text, family.Source, bold, size), key =>
        {
            var ft = new FormattedText(key.Item1, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(family, FontStyles.Normal, key.Item3 ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), key.Item4, Brushes.Black, 1.0);
            var g = ft.BuildGeometry(new Point(0, -ft.Baseline));
            g.Freeze();
            var b = g.Bounds;
            return (g, ft.WidthIncludingTrailingWhitespace, b.IsEmpty ? 0 : b.Top, b.IsEmpty ? 0 : b.Bottom);
        });
        var box = new Box { W = width, A = Math.Max(0, -top), D = Math.Max(0, bottom) };
        if (!shape.IsEmpty()) box.Ink.Add((Ink(shape, c), default));
        return box;
    }

    private static MathInk Ink(Geometry g, Ctx c, bool stroke = false, double thickness = 0, bool cancel = false) =>
        new() { Shape = g, Stroke = stroke, Thickness = thickness, Colour = c.Colour, Names = c.Names, Item = c.Item, Cancel = cancel };

    private static double Rule(Ctx c) => Math.Max(1, 0.055 * c.Size);
    private static double Axis(Ctx c) => 0.25 * c.Size;

    // ------------------------------------------------------------------------------------------------ powers and indexes

    private static Box Scripts(Box b, MathNode? sup, MathNode? sub, Ctx c, MathNode? baseNode = null)
    {
        // A brace over or under a part takes its note (the power or index) over or under it, centred.
        if (baseNode is MathAccent { Accent: "overbrace" or "underbrace" } brace && (brace.Accent == "overbrace" ? sup : sub) is { } note)
        {
            var noted = Accent(brace with { Note = note }, c);
            return brace.Accent == "overbrace" ? sub is null ? noted : Scripts(noted, null, sub, c) : sup is null ? noted : Scripts(noted, sup, null, c);
        }
        var box = new Box { Class = b.Class };
        box.Put(b, 0, 0);
        var sc = c.Sup();
        Box? up = sup is null ? null : Node(sup, sc);
        Box? down = sub is null ? null : Node(sub, c.Sub());
        double u = b.Simple ? 0 : b.A - 0.39 * sc.Size;
        double v = b.Simple ? 0 : b.D + 0.05 * sc.Size;
        if (up is not null)
            u = Math.Max(u, Math.Max(c.Style == Style.Display ? 0.41 * c.Size : c.Cramped ? 0.29 * c.Size : 0.36 * c.Size, up.D + 0.11 * c.Size));
        if (down is not null)
        {
            v = Math.Max(v, up is null ? Math.Max(0.15 * c.Size, down.A - 0.34 * c.Size) : 0.25 * c.Size);
            if (up is not null)
            {
                double gap = (u - up.D) - (down.A - v);
                if (gap < 0.16 * c.Size) v += 0.16 * c.Size - gap;
            }
        }
        double width = b.W;
        if (up is not null)
        {
            box.Put(up, b.W + b.Slant, -u);
            width = Math.Max(width, b.W + b.Slant + up.W);
        }
        if (down is not null)
        {
            box.Put(down, b.W - b.Kern, v);
            width = Math.Max(width, b.W - b.Kern + down.W);
        }
        box.W = width + 0.05 * c.Size;
        box.A = Math.Max(b.A, up is null ? 0 : u + up.A);
        box.D = Math.Max(b.D, down is null ? 0 : v + down.D);
        return box;
    }

    // ------------------------------------------------------------------------------------------------ fractions and roots

    private static Box Fraction(MathFraction f, Ctx c)
    {
        var fc = f.Bar ? c.Fraction() : c.Fraction();
        var top = Node(f.Top, fc);
        var bottom = Node(f.Bottom, fc with { Cramped = true });
        double t = f.Bar ? Rule(c) : 0, axis = Axis(c);
        bool display = c.Style == Style.Display;
        double u = display ? 0.68 * c.Size : 0.39 * c.Size;
        double v = display ? 0.69 * c.Size : 0.35 * c.Size;
        double gap = f.Bar ? (display ? 3 * t : t) : (display ? 7 * Rule(c) : 3 * Rule(c));
        if (f.Bar)
        {
            double above = (u - top.D) - (axis + t / 2);
            if (above < gap) u += gap - above;
            double below = (axis - t / 2) - (bottom.A - v);
            if (below < gap) v += gap - below;
        }
        else
        {
            double between = (u - top.D) - (bottom.A - v);
            if (between < gap) { u += (gap - between) / 2; v += (gap - between) / 2; }
        }
        double pad = 0.12 * c.Size;
        double w = Math.Max(top.W, bottom.W) + 2 * pad;
        var box = new Box { W = w, A = u + top.A, D = v + bottom.D, Class = MathClass.Inner };
        // In the order a person writes it: the top, the bar, then the bottom.
        box.Put(top, (w - top.W) / 2, -u);
        if (f.Bar)
        {
            var bar = new RectangleGeometry(new Rect(pad * 0.4, -axis - t / 2, w - pad * 0.8, t));
            bar.Freeze();
            box.Ink.Add((Ink(bar, c), default));
        }
        box.Put(bottom, (w - bottom.W) / 2, v);
        if (f.Open is null && f.Close is null) return box;
        return Fence(box, f.Open ?? ".", f.Close ?? ".", c, MathClass.Inner);
    }

    private static Box Root(MathRoot r, Ctx c)
    {
        var body = Node(r.Body, c with { Cramped = true });
        double t = Rule(c), gap = (c.Style == Style.Display ? 0.2 : 0.12) * c.Size;
        double top = -(Math.Max(body.A, 0.7 * c.Size) + gap + t / 2);
        double bottom = Math.Max(body.D, 0.2 * c.Size) + 0.05 * c.Size;
        double h = bottom - top;
        double sw = Math.Min(0.75 * c.Size, 0.5 * c.Size + 0.06 * h);
        Box? index = r.Index is null ? null : Node(r.Index, c with { Style = Style.ScriptScript });
        double shift = index is null ? 0 : Math.Max(0, index.W - 0.45 * sw);

        var sign = new StreamGeometry();
        using (var g = sign.Open())
        {
            g.BeginFigure(new Point(shift, top + 0.62 * h), false, false);
            g.LineTo(new Point(shift + 0.2 * sw, top + 0.5 * h), true, true);
            g.LineTo(new Point(shift + 0.48 * sw, top + h), true, true);
            g.LineTo(new Point(shift + sw, top), true, true);
            g.LineTo(new Point(shift + sw + body.W + 0.12 * c.Size, top), true, true);
        }
        sign.Freeze();
        var box = new Box { W = shift + sw + body.W + 0.18 * c.Size, A = -top + t, D = bottom, Class = MathClass.Ordinary };
        box.Ink.Add((Ink(sign, c, stroke: true, thickness: t * 1.15), default));
        box.Put(body, shift + sw + 0.06 * c.Size, 0);
        if (index is not null)
        {
            double y = top + 0.5 * h - 0.08 * c.Size - index.D;
            box.Put(index, 0, y);
            box.A = Math.Max(box.A, -(y - index.A));
        }
        return box;
    }

    // ------------------------------------------------------------------------------------------------ big operators

    private static Box BigOperator(MathBigOperator o, Ctx c)
    {
        Box sign;
        bool display = c.Style == Style.Display;
        if (o.Function) sign = Glyph(o.Symbol, c, MathFont, c.Bold);
        else
        {
            bool integral = o.Symbol is "∫" or "∬" or "∭" or "∮";
            double scale = display ? integral ? 1.75 : 1.45 : integral ? 1.25 : 1.1;
            var glyph = Glyph(o.Symbol, c, MathFont, false, scale);
            // Centred on the maths axis, where fraction bars and the middle of "=" sit.
            double middle = (glyph.D - glyph.A) / 2;
            double dy = -Axis(c) - middle;
            // An integral's limits hug its slant: the upper one at its top right, the lower one tucked under its foot.
            sign = new Box { W = glyph.W, A = glyph.A - dy, D = glyph.D + dy, Kern = integral ? (display ? 0.42 : 0.25) * c.Size : 0 };
            sign.Put(glyph, 0, dy);
        }
        sign.Class = MathClass.Operator;
        if (o.Over is null && o.Under is null) return sign;
        bool limits = o.Limits && (display || o.Function && !c.Small);
        if (!limits)
        {
            var beside = Scripts(sign, o.Over, o.Under, c);
            beside.Class = MathClass.Operator;
            return beside;
        }
        var sc = c.Sup();
        Box? over = o.Over is null ? null : Node(o.Over, sc);
        Box? under = o.Under is null ? null : Node(o.Under, c.Sub());
        double w = Math.Max(sign.W, Math.Max(over?.W ?? 0, under?.W ?? 0));
        var box = new Box { W = w, A = sign.A, D = sign.D, Class = MathClass.Operator };
        box.Put(sign, (w - sign.W) / 2, 0);
        double gap = 0.15 * c.Size;
        if (over is not null)
        {
            double y = -(sign.A + gap + over.D);
            box.Put(over, (w - over.W) / 2, y);
            box.A = -(y - over.A);
        }
        if (under is not null)
        {
            double y = sign.D + gap + under.A;
            box.Put(under, (w - under.W) / 2, y);
            box.D = y + under.D;
        }
        return box;
    }

    // ------------------------------------------------------------------------------------------------ brackets

    private static Box Fenced(MathFenced f, Ctx c) => Fence(Node(f.Body, c), f.Open, f.Close, c, MathClass.Inner);

    /// <summary><paramref name="body"/> between brackets tall enough for it, centred on the maths axis.</summary>
    private static Box Fence(Box body, string open, string close, Ctx c, MathClass kind)
    {
        double axis = Axis(c);
        double half = Math.Max(Math.Max(body.A - axis, body.D + axis), 0.5 * c.Size) * 1.06 + 0.04 * c.Size;
        var box = new Box { Class = kind };
        double x = 0;
        Box Side(string d, bool right)
        {
            // Short brackets are the font's own; taller ones are drawn to fit.
            if (half <= 0.66 * c.Size && d != ".")
            {
                var glyph = Glyph(d, c, MathFont, false);
                return glyph;
            }
            return Bracket(d, right, -axis - half, -axis + half, c);
        }
        var left = Side(open, false);
        box.Put(left, x, 0);
        x += left.W + (open == "." ? 0 : 0.04 * c.Size);
        box.Put(body, x, 0);
        x += body.W + (close == "." ? 0 : 0.04 * c.Size);
        var right = Side(close, true);
        box.Put(right, x, 0);
        x += right.W;
        box.W = x;
        box.A = Math.Max(body.A, Math.Max(left.A, right.A));
        box.D = Math.Max(body.D, Math.Max(left.D, right.D));
        return box;
    }

    /// <summary>A bracket drawn from <paramref name="top"/> to <paramref name="bottom"/> (y from the baseline).</summary>
    private static Box Bracket(string d, bool right, double top, double bottom, Ctx c)
    {
        if (d == ".") return new Box { Class = null };
        double h = bottom - top, t = Rule(c) * 1.35;
        double w = Math.Clamp(0.28 * c.Size + 0.05 * h, 0.3 * c.Size, 0.6 * c.Size);
        // Drawn as the opening bracket, then turned round for the closing one.
        string shape = d switch { ")" => "(", "]" => "[", "}" => "{", "⟩" => "⟨", "⌋" => "⌊", "⌉" => "⌈", _ => d };
        bool mirror = shape != d || right && d is "|" or "‖";
        var g = new StreamGeometry();
        double mid = (top + bottom) / 2;
        using (var p = g.Open())
        {
            switch (shape)
            {
                case "(":
                    p.BeginFigure(new Point(w * 0.85, top), false, false);
                    p.BezierTo(new Point(w * 0.05, top + h * 0.2), new Point(w * 0.05, bottom - h * 0.2), new Point(w * 0.85, bottom), true, true);
                    break;
                case "[":
                    p.BeginFigure(new Point(w * 0.8, top), false, false);
                    p.LineTo(new Point(w * 0.3, top), true, true);
                    p.LineTo(new Point(w * 0.3, bottom), true, true);
                    p.LineTo(new Point(w * 0.8, bottom), true, true);
                    break;
                case "{":
                    p.BeginFigure(new Point(w * 0.85, top), false, false);
                    p.BezierTo(new Point(w * 0.45, top), new Point(w * 0.5, top + h * 0.04), new Point(w * 0.5, top + h * 0.12), true, true);
                    p.LineTo(new Point(w * 0.5, mid - h * 0.1), true, true);
                    p.BezierTo(new Point(w * 0.5, mid - h * 0.03), new Point(w * 0.3, mid), new Point(w * 0.1, mid), true, true);
                    p.BezierTo(new Point(w * 0.3, mid), new Point(w * 0.5, mid + h * 0.03), new Point(w * 0.5, mid + h * 0.1), true, true);
                    p.LineTo(new Point(w * 0.5, bottom - h * 0.12), true, true);
                    p.BezierTo(new Point(w * 0.5, bottom - h * 0.04), new Point(w * 0.45, bottom), new Point(w * 0.85, bottom), true, true);
                    break;
                case "⟨":
                    p.BeginFigure(new Point(w * 0.8, top), false, false);
                    p.LineTo(new Point(w * 0.2, mid), true, true);
                    p.LineTo(new Point(w * 0.8, bottom), true, true);
                    break;
                case "⌊":
                    p.BeginFigure(new Point(w * 0.3, top), false, false);
                    p.LineTo(new Point(w * 0.3, bottom), true, true);
                    p.LineTo(new Point(w * 0.8, bottom), true, true);
                    break;
                case "⌈":
                    p.BeginFigure(new Point(w * 0.8, top), false, false);
                    p.LineTo(new Point(w * 0.3, top), true, true);
                    p.LineTo(new Point(w * 0.3, bottom), true, true);
                    break;
                case "‖":
                    p.BeginFigure(new Point(w * 0.35, top), false, false);
                    p.LineTo(new Point(w * 0.35, bottom), true, true);
                    p.BeginFigure(new Point(w * 0.65, top), false, false);
                    p.LineTo(new Point(w * 0.65, bottom), true, true);
                    break;
                case "/":
                    p.BeginFigure(new Point(w * 0.85, top), false, false);
                    p.LineTo(new Point(w * 0.15, bottom), true, true);
                    break;
                default: // |
                    p.BeginFigure(new Point(w * 0.5, top), false, false);
                    p.LineTo(new Point(w * 0.5, bottom), true, true);
                    break;
            }
        }
        if (mirror) g.Transform = new ScaleTransform(-1, 1, w / 2, 0);
        g.Freeze();
        var box = new Box { W = w, A = -top + t / 2, D = bottom + t / 2, Class = right ? MathClass.Close : MathClass.Open };
        box.Ink.Add((Ink(g, c, stroke: true, thickness: t), default));
        return box;
    }

    // ------------------------------------------------------------------------------------------------ matrices

    private static Box Matrix(MathMatrix m, Ctx c)
    {
        var cc = c.Style == Style.Display ? c with { Style = Style.Text } : c;
        var cells = m.Rows.Select(r => r.Select(cell => Node(cell, cc)).ToList()).ToList();
        int columns = cells.Max(r => r.Count);
        var widths = Enumerable.Range(0, columns).Select(k => cells.Where(r => k < r.Count).Select(r => r[k].W).DefaultIfEmpty(0).Max()).ToArray();
        double rowGap = 0.32 * c.Size, colGap = m.Cases ? 1.0 * c.Size : 0.85 * c.Size;
        bool aligned = m.Aligned;
        var tops = new List<(double A, double D)>();
        foreach (var r in cells) tops.Add((Math.Max(0.72 * c.Size, r.Max(b => b.A)), Math.Max(0.26 * c.Size, r.Max(b => b.D))));
        double height = tops.Sum(t => t.A + t.D) + rowGap * (cells.Count - 1);
        double y0 = -Axis(c) - height / 2;
        var grid = new Box { Class = MathClass.Ordinary };
        double y = y0;
        for (int r = 0; r < cells.Count; r++)
        {
            y += tops[r].A;
            double x = 0;
            for (int k = 0; k < columns; k++)
            {
                if (k < cells[r].Count)
                {
                    var cell = cells[r][k];
                    // Cases and lined-up working: left-aligned (each "=" column after a right-aligned one); matrices: centred.
                    double dx = m.Cases ? 0 : aligned ? (k % 2 == 0 ? widths[k] - cell.W : 0) : (widths[k] - cell.W) / 2;
                    grid.Put(cell, x + dx, y);
                }
                x += widths[k] + (k < columns - 1 ? (aligned && k % 2 == 0 ? 0.28 * c.Size : colGap) : 0);
            }
            grid.W = Math.Max(grid.W, x);
            y += tops[r].D + rowGap;
        }
        grid.A = -y0;
        grid.D = y0 + height;
        if (m.Open.Length == 0 && m.Close.Length == 0) return grid;
        var padded = new Box { W = grid.W + 0.3 * c.Size, A = grid.A + 0.1 * c.Size, D = grid.D + 0.1 * c.Size, Class = MathClass.Ordinary };
        padded.Put(grid, 0.15 * c.Size, 0);
        return Fence(padded, m.Open.Length > 0 ? m.Open : ".", m.Close.Length > 0 ? m.Close : ".", c, MathClass.Inner);
    }

    // ------------------------------------------------------------------------------------------------ accents

    private static Box Accent(MathAccent a, Ctx c)
    {
        var body = Node(a.Body, c with { Cramped = true });
        double t = Rule(c);
        var box = new Box { W = body.W, A = body.A, D = body.D, Class = a.Accent == "note" ? body.Class : MathClass.Ordinary };
        box.Put(body, 0, 0);
        double cx = body.W / 2 + (body.Simple ? body.Slant : 0);
        double over = -(Math.Max(body.A, 0.45 * c.Size) + 0.12 * c.Size);
        var g = new StreamGeometry();
        bool fill = false;
        double extra = 0.14 * c.Size;
        using (var p = g.Open())
        {
            switch (a.Accent)
            {
                case "bar":
                    p.BeginFigure(new Point(body.Simple ? cx - 0.28 * c.Size : 0.04 * c.Size, over), false, false);
                    p.LineTo(new Point(body.Simple ? cx + 0.28 * c.Size : body.W - 0.04 * c.Size, over), true, true);
                    break;
                case "underline":
                    double under = Math.Max(body.D, 0.1 * c.Size) + 0.1 * c.Size;
                    p.BeginFigure(new Point(0, under), false, false);
                    p.LineTo(new Point(body.W, under), true, true);
                    box.D = under + t;
                    extra = 0;
                    break;
                case "vec" or "leftvec":
                {
                    double from = body.Simple ? cx - 0.3 * c.Size : 0.02 * c.Size, to = body.Simple ? cx + 0.3 * c.Size : body.W - 0.02 * c.Size;
                    double y = over - 0.04 * c.Size, head = 0.12 * c.Size;
                    if (a.Accent == "leftvec") (from, to) = (to, from);
                    double dir = Math.Sign(to - from);
                    p.BeginFigure(new Point(from, y), false, false);
                    p.LineTo(new Point(to, y), true, true);
                    p.BeginFigure(new Point(to - dir * head, y - head * 0.7), false, false);
                    p.LineTo(new Point(to, y), true, true);
                    p.LineTo(new Point(to - dir * head, y + head * 0.7), true, true);
                    extra = 0.22 * c.Size;
                    break;
                }
                case "hat":
                {
                    double hw = Math.Min(Math.Max(0.22 * c.Size, body.W * 0.45), 1.2 * c.Size);
                    p.BeginFigure(new Point(cx - hw, over + 0.02 * c.Size), false, false);
                    p.LineTo(new Point(cx, over - 0.16 * c.Size), true, true);
                    p.LineTo(new Point(cx + hw, over + 0.02 * c.Size), true, true);
                    extra = 0.26 * c.Size;
                    break;
                }
                case "tilde":
                {
                    double hw = Math.Min(Math.Max(0.22 * c.Size, body.W * 0.45), 1.2 * c.Size), y = over - 0.06 * c.Size, k = 0.08 * c.Size;
                    p.BeginFigure(new Point(cx - hw, y + k * 0.4), false, false);
                    p.BezierTo(new Point(cx - hw * 0.5, y - k * 1.6), new Point(cx + hw * 0.5, y + k * 1.6), new Point(cx + hw, y - k * 0.4), true, true);
                    extra = 0.22 * c.Size;
                    break;
                }
                case "dot" or "ddot":
                {
                    fill = true;
                    double r = 0.055 * c.Size, y = over - 0.02 * c.Size;
                    foreach (double x in a.Accent == "dot" ? new[] { cx } : new[] { cx - 0.13 * c.Size, cx + 0.13 * c.Size })
                    {
                        p.BeginFigure(new Point(x - r, y), true, true);
                        p.ArcTo(new Point(x + r, y), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                        p.ArcTo(new Point(x - r, y), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                    }
                    break;
                }
                case "overbrace" or "underbrace":
                {
                    bool up = a.Accent == "overbrace";
                    double y = up ? over - 0.05 * c.Size : Math.Max(body.D, 0.1 * c.Size) + 0.12 * c.Size;
                    double k = (up ? -1 : 1) * 0.16 * c.Size, mid = body.W / 2, w = body.W;
                    p.BeginFigure(new Point(0, y), false, false);
                    p.BezierTo(new Point(0, y + k * 0.6), new Point(mid * 0.15, y + k * 0.5), new Point(mid * 0.4, y + k * 0.5), true, true);
                    p.LineTo(new Point(mid * 0.85, y + k * 0.5), true, true);
                    p.BezierTo(new Point(mid * 0.95, y + k * 0.5), new Point(mid, y + k * 0.8), new Point(mid, y + k * 1.1), true, true);
                    p.BezierTo(new Point(mid, y + k * 0.8), new Point(mid * 1.05, y + k * 0.5), new Point(mid * 1.15, y + k * 0.5), true, true);
                    p.LineTo(new Point(w - mid * 0.4, y + k * 0.5), true, true);
                    p.BezierTo(new Point(w - mid * 0.15, y + k * 0.5), new Point(w, y + k * 0.6), new Point(w, y), true, true);
                    if (up) extra = 0.3 * c.Size;
                    else { box.D = y + Math.Abs(k) * 1.1 + t; extra = 0; }
                    if (a.Note is { } note)
                    {
                        var small = Node(note, c.Sup());
                        double ny = up ? y + k * 1.1 - 0.1 * c.Size - small.D : y + k * 1.1 + 0.1 * c.Size + small.A;
                        box.Put(small, (body.W - small.W) / 2, ny);
                        box.W = Math.Max(box.W, small.W);
                        if (up) box.A = Math.Max(box.A, -(ny - small.A));
                        else box.D = Math.Max(box.D, ny + small.D);
                    }
                    break;
                }
                case "note":
                {
                    var small = Node(a.Note!, c.Sup());
                    double w = Math.Max(body.W, small.W);
                    var centred = new Box { W = w, A = body.A, D = body.D, Class = body.Class };
                    centred.Put(body, (w - body.W) / 2, 0);
                    double ny = a.Under ? body.D + 0.1 * c.Size + small.A : -(body.A + 0.1 * c.Size + small.D);
                    centred.Put(small, (w - small.W) / 2, ny);
                    if (a.Under) centred.D = ny + small.D; else centred.A = -(ny - small.A);
                    return centred;
                }
            }
        }
        g.Freeze();
        box.Ink.Add((Ink(g, c, stroke: !fill, thickness: t), default));
        if (a.Accent is not ("underline" or "underbrace")) box.A = Math.Max(box.A, -over + extra);
        return box;
    }

    // ------------------------------------------------------------------------------------------------ colours, names, crossing out

    private static Box Styled(MathStyled st, Ctx c)
    {
        var inner = c with
        {
            Colour = st.Colour is { } name ? Named(name) ?? c.Colour : c.Colour,
            Bold = c.Bold || st.Bold,
            Names = st.Name is { } part ? c.Names.Append(part).ToArray() : c.Names,
        };
        var body = Node(st.Body, inner);
        if (!st.Cancel && !st.Boxed) return body;
        var box = new Box { W = body.W, A = body.A, D = body.D, Class = body.Class, Simple = body.Simple };
        double t = Rule(c);
        if (st.Boxed)
        {
            double pad = 0.18 * c.Size;
            box.W = body.W + 2 * pad;
            box.A = body.A + pad;
            box.D = body.D + pad;
            box.Put(body, pad, 0);
            var frame = new RectangleGeometry(new Rect(t / 2, -box.A + t / 2, box.W - t, box.A + box.D - t));
            frame.Freeze();
            box.Ink.Add((Ink(frame, inner, stroke: true, thickness: t), default));
        }
        else box.Put(body, 0, 0);
        if (st.Cancel)
        {
            var line = new LineGeometry(new Point(0, body.D + 0.05 * c.Size), new Point(box.W, -body.A - 0.05 * c.Size));
            line.Freeze();
            box.Ink.Add((Ink(line, inner, stroke: true, thickness: t * 1.4, cancel: true), default));
        }
        return box;
    }

    /// <summary>A colour named as in print (red, blue…), or written "#RRGGBB".</summary>
    internal static Color? Named(string name) => name.Trim().ToLowerInvariant() switch
    {
        "red" => Color.FromRgb(0xEF, 0x44, 0x44), "blue" => Color.FromRgb(0x3B, 0x82, 0xF6), "green" => Color.FromRgb(0x22, 0xC5, 0x5E),
        "orange" => Color.FromRgb(0xF9, 0x73, 0x16), "purple" or "violet" => Color.FromRgb(0xA8, 0x55, 0xF7), "teal" => Color.FromRgb(0x14, 0xB8, 0xA6),
        "cyan" => Color.FromRgb(0x06, 0xB6, 0xD4), "magenta" or "pink" => Color.FromRgb(0xEC, 0x48, 0x99), "yellow" => Color.FromRgb(0xFA, 0xCC, 0x15),
        "brown" => Color.FromRgb(0xA1, 0x62, 0x07), "gray" or "grey" => Color.FromRgb(0x9C, 0xA3, 0xAF), "black" => Colors.Black, "white" => Colors.White,
        _ => Colour.Parse(name) is { } c ? Color.FromArgb(c.A, c.R, c.G, c.B) : null,
    };
}
