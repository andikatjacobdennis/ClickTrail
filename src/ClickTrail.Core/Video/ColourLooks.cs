namespace ClickTrail.Core.Video;

/// <summary>
/// Curves of a look: each a smooth line through points [in, out], from 0 (black) to 1 (white). [[0.25, 0.18], [0.75, 0.84]]
/// is an S: darker darks, brighter brights. Black and white stay where they are unless a point is given at 0 or 1.
/// </summary>
public sealed class LookCurves
{
    /// <summary>Brightness: red, green and blue alike.</summary>
    public List<double[]>? All { get; set; }
    /// <summary>Only the red in each colour (more of it is warmer, less is greener and bluer).</summary>
    public List<double[]>? Red { get; set; }
    /// <summary>Only the green in each colour.</summary>
    public List<double[]>? Green { get; set; }
    /// <summary>Only the blue in each colour.</summary>
    public List<double[]>? Blue { get; set; }

    internal IEnumerable<(string Name, List<double[]>? Points)> Each() => new[] { ("all", All), ("red", Red), ("green", Green), ("blue", Blue) };

    internal IEnumerable<string> Problems(string name)
    {
        foreach (var (curve, points) in Each())
        {
            if (points is null) continue;
            if (points.Count is < 1 or > 16 || points.Any(p => p is not { Length: 2 } || p.Any(v => v is not (>= 0 and <= 1))))
                yield return $"\"{name}.{curve}\" must be 1 to 16 points [in, out], each number from 0 (black) to 1 (white).";
            else if (points.Select(p => p[0]).Distinct().Count() < points.Count)
                yield return $"\"{name}.{curve}\": two points have the same first number; each brightness goes to one place.";
        }
    }
}

/// <summary>
/// One colour range changed on its own: every shade of "from" becomes the matching shade of "to" (a blue made teal), the
/// colours beside it less and less, and greys and all other colours stay as they are.
/// </summary>
public sealed class ColourChange
{
    /// <summary>The colour to change, as it is in the picture ("#2563EB").</summary>
    public string? From { get; set; }
    /// <summary>What it becomes ("#14B8A6"; a grey takes the colour out).</summary>
    public string? To { get; set; }
    /// <summary>How far to either side it reaches, in degrees round the colour wheel (5 to 120; 30 is a colour with its close neighbours). The outer half fades out.</summary>
    public double Range { get; set; } = 30;

    internal IEnumerable<string> Problems(string name)
    {
        foreach (var (what, value) in new[] { ("from", From), ("to", To) })
            if (Colour.Parse(value) is null) yield return $"\"{name}.{what}\" must be a colour like \"#2563EB\".";
        if (Colour.Parse(From) is { } from && ColourWheel.Of(from.R / 255.0, from.G / 255.0, from.B / 255.0) is var (l, c, _) && ChangeSet.Strong(l, c) < ChangeSet.Weak)
            yield return $"\"{name}.from\": \"{From}\" is nearly a grey, and greys are left as they are; give the colour to change.";
        if (Range is not (>= 5 and <= 120)) yield return $"\"{name}.range\" must be 5 to 120 degrees.";
    }
}

/// <summary>
/// Black and white, with how bright each colour turns: 0 is black, 1 is white. What is not given turns as bright as the eye
/// sees it. Whites and greys stay as they are, so text stays as easy to read.
/// </summary>
public sealed class GreyMix
{
    /// <summary>How bright pure red turns (0.3 without one).</summary>
    public double Red { get; set; } = 0.3;
    /// <summary>How bright pure yellow turns (0.89).</summary>
    public double Yellow { get; set; } = 0.89;
    /// <summary>How bright pure green turns (0.59).</summary>
    public double Green { get; set; } = 0.59;
    /// <summary>How bright the blue-green between green and blue turns (0.7).</summary>
    public double Cyan { get; set; } = 0.7;
    /// <summary>How bright pure blue turns (0.11).</summary>
    public double Blue { get; set; } = 0.11;
    /// <summary>How bright pink, between red and blue, turns (0.41).</summary>
    public double Magenta { get; set; } = 0.41;
    /// <summary>A colour laid over the greys: "brown" (warm, as an old photo), "blue" (cool) or a colour like "#7A5C3E". Black and white stay pure.</summary>
    public string? Tint { get; set; }
    /// <summary>How strong the tint is (0 to 1; 0.6 without one).</summary>
    public double TintStrength { get; set; } = 0.6;

    /// <summary>The tint's colour (each 0 to 1), or null without one.</summary>
    internal (double R, double G, double B)? TintColour() => Tint?.Trim().ToLowerInvariant() switch
    {
        null or "" => null,
        "brown" => (0x9C / 255.0, 0x6B / 255.0, 0x3D / 255.0),
        "blue" => (0x3D / 255.0, 0x6B / 255.0, 0x9C / 255.0),
        _ => Colour.Parse(Tint) is { } c ? (c.R / 255.0, c.G / 255.0, c.B / 255.0) : null,
    };

    internal IEnumerable<string> Problems(string name)
    {
        foreach (var (what, value) in new[] { ("red", Red), ("yellow", Yellow), ("green", Green), ("cyan", Cyan), ("blue", Blue), ("magenta", Magenta), ("tintStrength", TintStrength) })
            if (value is not (>= 0 and <= 1)) yield return $"\"{name}.{what}\" must be 0 to 1.";
        if (!string.IsNullOrWhiteSpace(Tint) && TintColour() is null) yield return $"\"{name}.tint\" must be \"brown\", \"blue\" or a colour like \"#7A5C3E\".";
    }
}

/// <summary>A smooth line through points that never swings past them: what lies between two points stays between their values.</summary>
public sealed class ToneCurve
{
    private readonly double[] _x, _y, _slope;

    public ToneCurve(IEnumerable<double[]> points)
    {
        var p = points.Where(q => q is { Length: 2 }).Select(q => (X: Math.Clamp(q[0], 0, 1), Y: Math.Clamp(q[1], 0, 1))).OrderBy(q => q.X).ToList();
        if (p.Count == 0 || p[0].X > 0) p.Insert(0, (0, 0));
        if (p[^1].X < 1) p.Add((1, 1));
        for (int i = p.Count - 1; i > 0; i--) if (p[i].X - p[i - 1].X < 1e-6) p.RemoveAt(i);
        int n = p.Count;
        _x = p.Select(q => q.X).ToArray();
        _y = p.Select(q => q.Y).ToArray();
        _slope = new double[n];
        double Rise(int i) => (_y[i + 1] - _y[i]) / (_x[i + 1] - _x[i]);
        if (n < 2) return;
        _slope[0] = Rise(0);
        _slope[n - 1] = Rise(n - 2);
        for (int i = 1; i < n - 1; i++)
        {
            // Flat at a top or a bottom; else a mean of the two rises that leans to the smaller, so nothing is overshot.
            double a = Rise(i - 1), b = Rise(i), ha = _x[i] - _x[i - 1], hb = _x[i + 1] - _x[i];
            _slope[i] = a * b <= 0 ? 0 : 3 * (ha + hb) / ((2 * hb + ha) / a + (hb + 2 * ha) / b);
        }
    }

    public double At(double x)
    {
        x = Math.Clamp(x, 0, 1);
        int i = 0;
        while (i < _x.Length - 2 && x > _x[i + 1]) i++;
        double h = _x[i + 1] - _x[i], t = (x - _x[i]) / h, u = 1 - t;
        return Math.Clamp(_y[i] * (1 + 2 * t) * u * u + _slope[i] * h * t * u * u + _y[i + 1] * t * t * (3 - 2 * t) - _slope[i + 1] * h * t * t * u, 0, 1);
    }
}

/// <summary>A look's curves made ready: brightness first, then each colour's own.</summary>
public sealed class CurveSet
{
    private readonly ToneCurve? _all, _red, _green, _blue;

    private CurveSet(LookCurves c)
    {
        static ToneCurve? Made(List<double[]>? points) => points is { Count: > 0 } ? new ToneCurve(points) : null;
        (_all, _red, _green, _blue) = (Made(c.All), Made(c.Red), Made(c.Green), Made(c.Blue));
    }

    /// <summary>The curves, or null when none is given.</summary>
    public static CurveSet? Of(LookCurves? c) => c is null || c.Each().All(e => e.Points is not { Count: > 0 }) ? null : new CurveSet(c);

    public (double R, double G, double B) Apply(double r, double g, double b)
    {
        double One(ToneCurve? own, double v)
        {
            if (_all is not null) v = _all.At(v);
            return own?.At(v) ?? v;
        }
        return (One(_red, r), One(_green, g), One(_blue, b));
    }
}

/// <summary>
/// Colours as lightness, strength and a place round the colour wheel, evenly spaced to the eye: the same step looks as
/// large for a blue as for a yellow, and a colour made lighter keeps its hue.
/// </summary>
public static class ColourWheel
{
    /// <summary>Lightness (0 to 1), strength (0 for a grey, about 0.3 for the strongest) and hue (degrees).</summary>
    public static (double L, double C, double H) Of(double r, double g, double b)
    {
        var (l, a, bb) = Even(r, g, b);
        double h = Math.Atan2(bb, a) * 180 / Math.PI;
        return (l, Math.Sqrt(a * a + bb * bb), h < 0 ? h + 360 : h);
    }

    /// <summary>The colour as seen (0 to 1 each) for a lightness, strength and hue; a colour no screen can show loses strength until one can.</summary>
    public static (double R, double G, double B) Seen(double l, double c, double h)
    {
        double cos = Math.Cos(h * Math.PI / 180), sin = Math.Sin(h * Math.PI / 180);
        var full = Light(l, c * cos, c * sin);
        if (Shown(full)) return Encoded(full);
        double lo = 0, hi = 1;
        for (int i = 0; i < 12; i++)
        {
            double k = (lo + hi) / 2;
            if (Shown(Light(l, c * k * cos, c * k * sin))) lo = k; else hi = k;
        }
        return Encoded(Light(l, c * lo * cos, c * lo * sin));

        static bool Shown((double R, double G, double B) v) => Math.Min(v.R, Math.Min(v.G, v.B)) >= -1e-4 && Math.Max(v.R, Math.Max(v.G, v.B)) <= 1.0001;
        static (double, double, double) Encoded((double R, double G, double B) v) => (One(v.R), One(v.G), One(v.B));
        static double One(double v) => Looks.ToEncoded(Math.Clamp(v, 0, 1));
    }

    // From the light of red, green and blue to what the eye's three kinds of cone see, its cube root, and back.
    private static (double L, double A, double B) Even(double r, double g, double b)
    {
        r = Looks.ToLinear(r); g = Looks.ToLinear(g); b = Looks.ToLinear(b);
        double l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        double m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        double s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        return (0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s, 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s, 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
    }

    private static (double R, double G, double B) Light(double l0, double a, double b0)
    {
        double l = l0 + 0.3963377774 * a + 0.2158037573 * b0, m = l0 - 0.1055613458 * a - 0.0638541728 * b0, s = l0 - 0.0894841775 * a - 1.2914855480 * b0;
        l = l * l * l; m = m * m * m; s = s * s * s;
        return (4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s, -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s, -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s);
    }
}

/// <summary>The colour ranges a look changes, made ready.</summary>
public sealed class ChangeSet
{
    private readonly record struct One(double L, double C, double H, double ToL, double ToC, double ToH, double Range, double Full);
    private readonly One[] _all;

    private ChangeSet(One[] all) => _all = all;

    /// <summary>The changes that can be made, or null when there are none.</summary>
    public static ChangeSet? Of(IReadOnlyList<ColourChange>? changes)
    {
        var all = new List<One>();
        foreach (var c in changes ?? Array.Empty<ColourChange>())
        {
            if (c is null || Colour.Parse(c.From) is not { } from || Colour.Parse(c.To) is not { } to) continue;
            var (l, k, h) = ColourWheel.Of(from.R / 255.0, from.G / 255.0, from.B / 255.0);
            var (l2, k2, h2) = ColourWheel.Of(to.R / 255.0, to.G / 255.0, to.B / 255.0);
            if (k < 0.01) continue;
            all.Add(new One(l, k, h, l2, k2, k2 < 0.01 ? h : h2, Math.Clamp(c.Range, 5, 180), Math.Min(Whole, Strong(l, k))));
        }
        return all.Count == 0 ? null : new ChangeSet(all.ToArray());
    }

    /// <summary>Under <see cref="Weak"/> a colour is nearly a grey; from <see cref="Whole"/> on it is a colour altogether.</summary>
    internal const double Weak = 0.2, Whole = 0.35;

    /// <summary>
    /// How strong a colour is for how light it is (0 for a grey, about 1 for the strongest): a pale blue is a colour, a slate
    /// with as much blue in it is a grey.
    /// </summary>
    internal static double Strong(double l, double c) => c / (0.02 + 0.28 * Math.Sin(Math.PI * Math.Clamp(l, 0, 1)));

    /// <summary>
    /// How much of a colour (0 to 1) belongs to a range round <paramref name="hue"/>: all of it in the inner half of the range,
    /// less and less in the outer half, none past it, and none of a grey.
    /// </summary>
    /// <param name="full">How strong a colour must be to belong altogether (less when the colour named is a quiet one itself).</param>
    public static double Share(double l, double c, double h, double hue, double range, double full = Whole)
    {
        double off = Math.Abs(h - hue);
        if (off > 180) off = 360 - off;
        if (off >= range) return 0;
        double weak = full * Weak / Whole;
        return Smooth((Strong(l, c) - weak) / (full - weak)) * (1 - Smooth((off / range - 0.5) / 0.5));
    }

    private static double Smooth(double v) { v = Math.Clamp(v, 0, 1); return v * v * (3 - 2 * v); }

    public (double R, double G, double B) Apply(double r, double g, double b)
    {
        var (l, c, h) = ColourWheel.Of(r, g, b);
        double left = 1, dr = 0, dg = 0, db = 0;
        foreach (var x in _all)
        {
            double share = left * Share(l, c, h, x.H, x.Range, x.Full);
            if (share <= 0) continue;
            left -= share;
            // As much lighter or darker, stronger or quieter, and as far round the wheel as "to" is from "from".
            double light = l <= x.L ? l * x.ToL / Math.Max(1e-6, x.L) : 1 - (1 - l) * (1 - x.ToL) / Math.Max(1e-6, 1 - x.L);
            var (nr, ng, nb) = ColourWheel.Seen(light, c * x.ToC / x.C, h + x.ToH - x.H);
            dr += (nr - r) * share;
            dg += (ng - g) * share;
            db += (nb - b) * share;
        }
        return (r + dr, g + dg, b + db);
    }
}

/// <summary>A black and white mix made ready.</summary>
public sealed class GreySet
{
    private readonly double _red, _yellow, _green, _cyan, _blue, _magenta, _r, _g, _b;

    private GreySet(GreyMix m)
    {
        (_red, _yellow, _green, _cyan, _blue, _magenta) = (m.Red, m.Yellow, m.Green, m.Cyan, m.Blue, m.Magenta);
        if (m.TintColour() is not { } t) return;
        // The tint without its own brightness: it colours the greys and leaves them as bright.
        double y = 0.2126 * t.R + 0.7152 * t.G + 0.0722 * t.B, k = Math.Clamp(m.TintStrength, 0, 1);
        (_r, _g, _b) = ((t.R - y) * k, (t.G - y) * k, (t.B - y) * k);
    }

    public static GreySet? Of(GreyMix? m) => m is null ? null : new GreySet(m);

    /// <summary>How bright a colour turns: its white part as it is, then the two colours it is made of by how bright each of them turns.</summary>
    public double Brightness(double r, double g, double b)
    {
        double most = Math.Max(r, Math.Max(g, b)), least = Math.Min(r, Math.Min(g, b)), middle = r + g + b - most - least;
        double one = most == r ? _red : most == g ? _green : _blue, two = least == b ? _yellow : least == r ? _cyan : _magenta;
        return least + (middle - least) * two + (most - middle) * one;
    }

    public (double R, double G, double B) Apply(double r, double g, double b)
    {
        double y = Math.Clamp(Brightness(r, g, b), 0, 1), k = 4 * y * (1 - y);
        return (y + _r * k, y + _g * k, y + _b * k);
    }
}
