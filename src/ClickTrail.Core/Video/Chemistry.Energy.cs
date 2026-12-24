using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

public sealed partial class Chemistry
{
    /// <summary>The energy of a reaction as it goes on: its peak, its energy change, and the lower way a catalyst gives.</summary>
    public ChemistryEnergy? Energy { get; set; }
}

public sealed class ChemistryEnergy
{
    /// <summary>What it starts from, as formulae ("N2 + 3H2") or a word.</summary>
    public string Reactants { get; set; } = "reactants";
    /// <summary>What comes out of it, written the same way.</summary>
    public string Products { get; set; } = "products";
    /// <summary>The energy change: "-92 kJ/mol", or only "exothermic" or "endothermic".</summary>
    [JsonConverter(typeof(TextConverter))] public string Change { get; set; } = "exothermic";
    /// <summary>The activation energy: "335 kJ/mol"; without it the peak is only named.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Activation { get; set; }
    /// <summary>The activation energy with a catalyst: "150 kJ/mol"; or "yes" to show the lower peak without a number.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Catalyst { get; set; }
    /// <summary>The catalyst's name or formula.</summary>
    public string? With { get; set; }
}

/// <summary>The curve of a reaction's energy.</summary>
internal sealed class EnergyView : ChemistryView
{
    public override string Name => "energy";
    public override string Guide => """
        energy: { reactants: "N2 + 3H2", products: "2NH3", change: "-92 kJ/mol" (or "exothermic", "endothermic"), activation: "335", catalyst: "150", with: "Fe" }:
        the curve of a reaction, drawn to scale: its peak, the activation energy, the energy given out or taken in, and the lower peak a catalyst gives.
        """.TrimEnd();
    public override bool In(Chemistry c) => c.Energy is not null;
    public override IEnumerable<string?> Words(Chemistry c) => new[] { Formulae(c.Energy!.Reactants) ? null : c.Energy.Reactants, Formulae(c.Energy.Products) ? null : c.Energy.Products, c.Energy.With is { } w && ChemicalFormula.Try(w) is null ? w : null };

    private static bool Formulae(string text)
    {
        try { return ChemicalEquation.Sum(text).Count > 0; }
        catch (ChemistryException) { return false; }
    }

    private static readonly Regex Number = new(@"^([+\-−–]?\s*\d+(?:\.\d+)?)\s*(.*)$", RegexOptions.CultureInvariant);

    /// <summary>A number with its unit; null when it is not one.</summary>
    private static (double Value, string Unit)? Read(string? text)
    {
        if (text is null || Number.Match(text.Trim()) is not { Success: true } m) return null;
        return (double.Parse(m.Groups[1].Value.Replace(" ", "", StringComparison.Ordinal).Replace('−', '-').Replace('–', '-'), CultureInfo.InvariantCulture), m.Groups[2].Value.Trim());
    }

    /// <param name="Change">Null when only its direction is known.</param>
    internal sealed record Known(bool GivesOut, double? Change, double? Peak, bool Catalysed, double? Lower, string Unit, double DrawnChange, double DrawnPeak, double DrawnLower);

    internal static (Known? Made, IReadOnlyList<string> Problems) Work(ChemistryEnergy e)
    {
        var wrong = new List<string>();
        string said = e.Change.Trim().ToLowerInvariant();
        var change = Read(e.Change);
        bool? gives = change is { } c ? c.Value < 0 : said.StartsWith("exo", StringComparison.Ordinal) ? true : said.StartsWith("endo", StringComparison.Ordinal) ? false : null;
        if (gives is null) wrong.Add($"energy: \"change\" is \"{e.Change}\": write the energy change with its sign (\"-92 kJ/mol\"), or \"exothermic\" or \"endothermic\".");
        if (change is { Value: 0 }) wrong.Add("energy: the energy change is 0: give it its sign, below 0 when energy is given out.");
        var peak = Read(e.Activation);
        if (e.Activation is not null && peak is null) wrong.Add($"energy: \"activation\" is \"{e.Activation}\": write a number above 0, such as \"335 kJ/mol\".");
        bool catalysed = e.Catalyst is { } k && k.Trim().ToLowerInvariant() is not ("" or "no" or "false");
        var lower = Read(e.Catalyst);
        if (catalysed && lower is null && e.Catalyst!.Trim().ToLowerInvariant() is not ("yes" or "true")) wrong.Add($"energy: \"catalyst\" is the activation energy with it (\"150 kJ/mol\"), or \"yes\"; its name goes in \"with\".");
        if (e.With is not null && !catalysed) wrong.Add("energy: \"with\" names a catalyst: give its activation energy in \"catalyst\" too, or \"catalyst\": \"yes\".");
        var units = new[] { change, peak, lower }.Where(x => x is { Unit.Length: > 0 }).Select(x => x!.Value.Unit).Distinct().ToList();
        if (units.Count > 1) wrong.Add($"energy: the numbers have different units ({string.Join(", ", units)}): give them all in one.");
        double top = Math.Max(0, change?.Value ?? 0);
        if (peak is { } p && p.Value <= top) wrong.Add($"energy: the peak has to be above both levels: the activation energy ({ChemistryNumbers(p.Value)}) must be more than {(top > 0 ? $"the energy taken in ({ChemistryNumbers(top)})" : "0")}.");
        if (lower is { } l && l.Value <= top) wrong.Add($"energy: the peak with the catalyst has to be above both levels: more than {ChemistryNumbers(top)}.");
        if (lower is { } l2 && peak is { } p2 && l2.Value >= p2.Value) wrong.Add($"energy: a catalyst lowers the activation energy: {ChemistryNumbers(l2.Value)} is not below {ChemistryNumbers(p2.Value)}.");
        if (lower is not null && peak is null) wrong.Add("energy: give \"activation\" too when the catalyst's is given, so that both are drawn to scale.");
        if (Formulae(e.Reactants) && Formulae(e.Products))
        {
            var eq = ChemicalEquation.Parse($"{e.Reactants} -> {e.Products}");
            if (eq.Uneven().Count > 0) wrong.Add($"energy: the reaction does not balance: {EquationView.Unevenness(eq)}{(eq.Balanced().Numbers is { } n ? $". Balanced it is {eq.Short(n)}" : "")}.");
        }
        else
            foreach (var side in new[] { e.Reactants, e.Products })
                if (!Formulae(side) && side.Any(char.IsAsciiDigit)) wrong.Add($"energy: {Told(side)}");
        if (e.Reactants.Length > 40 || e.Products.Length > 40) wrong.Add("energy: \"reactants\" and \"products\" are 40 letters at most.");
        if (wrong.Count > 0) return (null, wrong);
        // Drawn to scale when the numbers are known; else as such a curve usually looks.
        double dc = change?.Value ?? (gives == true ? -60 : 45), dp = peak?.Value ?? Math.Max(0, dc) + Math.Max(45, Math.Abs(dc) * 0.8), dl = lower?.Value ?? Math.Max(0, dc) + (dp - Math.Max(0, dc)) * 0.5;
        return (new Known(gives!.Value, change?.Value, peak?.Value, catalysed, lower?.Value, units.FirstOrDefault() ?? "kJ/mol", dc, dp, dl), wrong);
        static string Told(string side) { try { ChemicalEquation.Sum(side); return ""; } catch (ChemistryException ex) { return ex.Message; } }
    }

    private static string ChemistryNumbers(double v) => v.ToString("0.###", CultureInfo.InvariantCulture).Replace('-', '−');

    public override IEnumerable<string> Problems(Chemistry c)
    {
        var (made, wrong) = Work(c.Energy!);
        foreach (var w in wrong) yield return w;
        if (made is not null) foreach (var more in TooMany(c, made.Catalysed ? 4 : 3)) yield return more;
    }

    public override string? Describe(Chemistry c)
    {
        var (k, _) = Work(c.Energy!);
        static string Shown(string side) => Formulae(side) ? string.Join(" + ", ChemicalEquation.Sum(side).Select(t => (t.Number > 1 ? t.Number.ToString(CultureInfo.InvariantCulture) : "") + t.Formula.Shown)) : side;
        return $"The energy of a reaction from {Shown(c.Energy!.Reactants)} to {Shown(c.Energy.Products)}: the curve goes up to a peak{(k!.Peak is { } p ? $" {ChemistryNumbers(p)} {k.Unit} above the start" : "")} and ends {(k.GivesOut ? "lower, so energy is given out (exothermic)" : "higher, so energy is taken in (endothermic)")}{(k.Change is { } h ? $", {ChemistryNumbers(Math.Abs(h))} {k.Unit}" : "")}.{(k.Catalysed ? $" With a catalyst the peak is lower{(k.Lower is { } l ? $": {ChemistryNumbers(l)} {k.Unit}" : "")}." : "")}";
    }

    public override ScenePlan Plan(Chemistry c, PlanInput input)
    {
        var e = c.Energy!;
        var k = Work(e).Made!;
        bool tall = input.Tall;
        var sheet = tall ? new FigureSheet(900, 1130) : new FigureSheet();
        double left = tall ? 70 : 130, right = tall ? 860 : 1480, foot = tall ? 850 : 640, top = tall ? 120 : 70;
        // The levels to scale, with room under the lower one for its name.
        double low = Math.Min(0, k.DrawnChange), highest = k.DrawnPeak, scale = (foot - 100 - (top + 40)) / (highest - low);
        double Y(double v) => foot - 100 - (v - low) * scale;
        double y0 = Y(0), y1 = Y(k.DrawnChange), yp = Y(k.DrawnPeak);
        double wide = right - left, x1 = left + wide * (tall ? 0.24 : 0.2), xp = left + wide * (tall ? 0.46 : 0.43), x2 = left + wide * (tall ? 0.68 : 0.64), x3 = left + wide * (tall ? 0.94 : 0.82), xs = left + 24;
        string Curve(double peak)
        {
            double a = (xp - x1) * 0.52, b = (x2 - xp) * 0.52;
            return FormattableString.Invariant($"M{xs},{y0:0.#} L{x1:0.#},{y0:0.#} C{x1 + a:0.#},{y0:0.#} {xp - a:0.#},{peak:0.#} {xp:0.#},{peak:0.#} C{xp + b:0.#},{peak:0.#} {x2 - b:0.#},{y1:0.#} {x2:0.#},{y1:0.#} L{x3:0.#},{y1:0.#}");
        }
        sheet.Lines(FormattableString.Invariant($"M{left},{top} L{left},{foot} L{right},{foot} M{left - 10},{top + 16} L{left},{top} L{left + 10},{top + 16} M{right - 16},{foot - 10} L{right},{foot} L{right - 16},{foot + 10}"), "soft", "none", 3);
        sheet.Label(left - 40, top - 26, 240, "energy", 27, "soft", "left");
        sheet.Label(right, foot + 28, 420, "progress of the reaction", 27, "soft", "right");
        static string Names(string side) => Formulae(side) ? string.Join(" + ", ChemicalEquation.Sum(side).Select(t => (t.Number > 1 ? t.Number.ToString(CultureInfo.InvariantCulture) : "") + t.Formula.Marked + (t.Formula.State is { } s ? $"({s})" : ""))) : Plain(side);
        double names = tall ? 29 : 34;
        double Fit(string text, double room) => Math.Min(names, room / Math.Max(1, ChemText.Width(text, 1)));
        string r = Names(e.Reactants), p = Names(e.Products);
        var at = Times(c, input, k.Catalysed ? 4 : 3, 1.5);
        sheet.Lines(FormattableString.Invariant($"M{xs},{y0:0.#} L{x1:0.#},{y0:0.#}"), "accent", "none", 6);
        Words(sheet, xs, y0 + 32, x1 - xs + 140, r, Fit(r, x1 - xs + (tall ? 70 : 110)), "ink", "left");
        var curve = sheet.Lines(Curve(yp), "accent", "none", 6);
        curve.Show(at[0], "draw", 1.6);

        double px = x3 - (tall ? 16 : 10);
        Words(sheet, px, y1 + 32, x3 - xp, p, Fit(p, x3 - x2 + (tall ? 60 : 120)), "ink", "right").Show(at[0] + 1.3);
        string Value(double? v, bool sign = false) => v is { } x ? $" {(sign ? "= " + (x > 0 ? "+" : "") : "")}{ChemistryNumbers(x)} {k.Unit}" : "";
        // The way up: from the level it starts at to the peak.
        Figure Arrow(double x, double from, double to, string ink, double t)
        {
            double dir = Math.Sign(to - from), tip = 15;
            var f = sheet.Lines(FormattableString.Invariant($"M{x:0.#},{from:0.#} L{x:0.#},{to:0.#} M{x - 9:0.#},{to - dir * tip:0.#} L{x:0.#},{to:0.#} L{x + 9:0.#},{to - dir * tip:0.#}"), ink, "none", 4);
            f.Show(t, "draw", 0.7);
            return f;
        }
        var guide = sheet.Lines(FormattableString.Invariant($"M{x1:0.#},{y0:0.#} L{x3 + (tall ? 10 : 40):0.#},{y0:0.#}"), "soft", "none", 2);
        guide.Dashed = true;
        guide.Show(at[1]);
        Arrow(xp, y0 - 3, yp + 5, "warn", at[1] + 0.2);
        var words = sheet.Label(xp + 16, yp - 34, tall ? 420 : 560, $"activation energy{Value(k.Peak)}", tall ? 27 : 30, "warn", "left", "semibold");
        words.Show(at[1] + 0.5);

        // The energy change stands at the end of the curve.
        double xh = x3 + (tall ? 4 : 26);
        Arrow(xh, y0, y1 + Math.Sign(y0 - y1) * 4, k.GivesOut ? "good" : "info", at[2]);
        string what = k.GivesOut ? "given out" : "taken in", kind = k.GivesOut ? "exothermic" : "endothermic";
        double yh = (y0 + y1) / 2;
        if (tall)
        {
            // On the free side of the starting level: over it when the products lie lower, under it when they lie higher.
            double mid = k.GivesOut ? y0 - 50 : y0 + 54;
            sheet.Label(right, mid - 18, 420, $"ΔH{Value(k.Change, true)}", 28, k.GivesOut ? "good" : "info", "right", "semibold").Show(at[2] + 0.4);
            sheet.Label(right, mid + 18, 420, k.GivesOut ? kind : $"energy {what}: {kind}", 26, "ink", "right", "semibold").Show(at[2] + 0.4);
        }
        else
        {
            sheet.Label(xh + 18, yh - 38, 1600 - xh - 30, $"ΔH{Value(k.Change, true)}", 29, k.GivesOut ? "good" : "info", "left", "semibold").Show(at[2] + 0.4);
            sheet.Label(xh + 18, yh, 1600 - xh - 30, $"energy {what}:", 27, "ink", "left").Show(at[2] + 0.4);
            sheet.Label(xh + 18, yh + 36, 1600 - xh - 30, kind, 27, "ink", "left", "semibold").Show(at[2] + 0.4);
        }
        var texts = new List<string>
        {
            Note(c, 0) ?? "The energy goes up to a peak first, and then down to the products.",
            Note(c, 1) ?? "The activation energy: what the particles need for the reaction to start.",
            Note(c, 2) ?? (k.GivesOut ? "The products have less energy than the reactants: the difference is given out." : "The products have more energy than the reactants: the difference is taken in."),
        };
        if (k.Catalysed)
        {
            double yc = Y(k.DrawnLower);
            var lower = sheet.Lines(Curve(yc), "violet", "none", 5);
            lower.Dashed = true;
            lower.Show(at[3], "fade", 0.6);
            string with = e.With is { Length: > 0 } w ? $"with {Marked(w)}" : "with a catalyst";
            // Beside the peak and outside both curves, with a piece of its line.
            double lx = xp + (x2 - xp) * 0.62 + (tall ? 0 : 24), ly = Math.Min(yc, y0 - 60) - (tall ? 40 : 30);
            var piece = sheet.Line(lx, ly, lx + 46, ly, "violet", 5);
            piece.Dashed = true;
            piece.Show(at[3] + 0.4);
            Words(sheet, lx + 58, ly, sheet.Width - lx - 70, $"{with}{(k.Lower is { } v ? $": {ChemistryNumbers(v)} {k.Unit}" : "")}", tall ? 25 : 28, "violet", "left").Show(at[3] + 0.4);
            texts.Add(Note(c, 3) ?? "A catalyst gives a way with a lower peak; the energy change stays the same.");
        }
        for (int i = 0; i < at.Length; i++)
        {
            var line = sheet.Label(sheet.Width / 2, tall ? 960 : 745, sheet.Width - 100, texts[i], 30, "ink", lines: tall ? 2 : 1);
            line.Show(at[i] + 0.1);
            if (i + 1 < at.Length) line.Hide(at[i + 1], 0.2);
        }
        return new FigurePlan(sheet) { Steps = at, End = Math.Max(at[^1] + 1.2, at[0] + 1.8) };
    }
}
