using System.Globalization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

public sealed partial class Chemistry
{
    /// <summary>Amounts worked out line by line, with their units: moles, masses, concentrations and gas volumes.</summary>
    public ChemistryAmounts? Amounts { get; set; }
}

public sealed class ChemistryAmounts
{
    /// <summary>The balanced reaction to go through when another substance is asked for: "2Mg + O2 -> 2MgO".</summary>
    public string? Equation { get; set; }
    /// <summary>What is known, each a number, a unit and a substance: "2.4 g Mg", "25.0 cm3 HCl", "0.100 mol/dm3 HCl".</summary>
    public List<string> Given { get; set; } = new();
    /// <summary>What is asked for, a unit and a substance: "g MgO", "mol NaOH", "mol/dm3 NaOH", "dm3 CO2", "g/mol NaCl".</summary>
    public string Find { get; set; } = "";
    /// <summary>The volume of one mole of gas in dm³: 24.0 at room temperature (as usual), 22.4 at 0 °C.</summary>
    public decimal? GasVolume { get; set; }
    /// <summary>The figures of the answer; without it as many as the least exact number that is known.</summary>
    public int? Figures { get; set; }
}

/// <summary>Amounts, worked out line by line.</summary>
internal sealed class AmountsView : ChemistryView
{
    public override string Name => "amounts";
    public override string Takes => "places";
    public override string Guide => """
        amounts: { given: ["2.4 g Mg"], find: "g MgO", equation: "2Mg + O2 -> 2MgO" }: the working, line by line with its units: molar mass, moles, the numbers of
        the equation, and what is asked for. Units: mg, g, kg, mol, cm3, dm3, mL, L, mol/dm3, mol/L, g/dm3; find may also be "g/mol NaCl" or "particles CO2".
        Without an equation it stays with one substance. A volume is a solution's when its concentration is known or asked for, else a gas's: gasVolume is
        one mole's (24.0 dm³; 22.4 at 0 °C). The answer has as many figures as the least exact number given; figures sets it. Two reactants: the one that
        runs out first is found.
        """.TrimEnd();
    public override bool In(Chemistry c) => c.Amounts is not null;

    internal enum What { Mass, Moles, Concentration, MassConcentration, Volume, Particles, MolarMass }

    private sealed record Unit(What What, decimal By, string Shown);

    private static readonly Dictionary<string, Unit> Units = new(StringComparer.Ordinal)
    {
        ["g"] = new(What.Mass, 1, "g"), ["kg"] = new(What.Mass, 1000, "kg"), ["mg"] = new(What.Mass, 0.001m, "mg"), ["mol"] = new(What.Moles, 1, "mol"), ["mmol"] = new(What.Moles, 0.001m, "mmol"),
        ["dm3"] = new(What.Volume, 1, "dm^3^"), ["cm3"] = new(What.Volume, 0.001m, "cm^3^"), ["m3"] = new(What.Volume, 1000, "m^3^"), ["L"] = new(What.Volume, 1, "L"), ["l"] = new(What.Volume, 1, "L"), ["mL"] = new(What.Volume, 0.001m, "mL"), ["ml"] = new(What.Volume, 0.001m, "mL"),
        ["mol/dm3"] = new(What.Concentration, 1, "mol/dm^3^"), ["mol/L"] = new(What.Concentration, 1, "mol/L"), ["mol/l"] = new(What.Concentration, 1, "mol/L"), ["M"] = new(What.Concentration, 1, "mol/L"),
        ["g/dm3"] = new(What.MassConcentration, 1, "g/dm^3^"), ["g/L"] = new(What.MassConcentration, 1, "g/L"), ["g/mol"] = new(What.MolarMass, 1, "g/mol"),
        ["particles"] = new(What.Particles, 1, "particles"), ["molecules"] = new(What.Particles, 1, "molecules"), ["atoms"] = new(What.Particles, 1, "atoms"),
    };

    /// <summary>One line of the working.</summary>
    /// <param name="Title">What is worked out.</param>
    /// <param name="Rule">How: "n = m ÷ M"; empty when the numbers say it.</param>
    internal sealed record Line(string Title, string Rule, string Numbers, string Result);

    internal sealed record Worked(IReadOnlyList<Line> Lines, decimal Value, string Answer, string Asked, ChemicalEquation? Equation, IReadOnlyList<string> Known);

    private sealed record Given(What What, decimal Value, string Text, int Figures, Unit Unit, ChemicalFormula Of, string Key);

    private static string Key(ChemicalFormula f) => f.State is { } s ? f.Short[..^(s.Length + 2)] : f.Short;

    private static string Units_(string text) => Regex.Replace(text.Replace("³", "3", StringComparison.Ordinal).Replace("^3", "3", StringComparison.Ordinal).Replace("⁻", "-", StringComparison.Ordinal).Replace("−", "-", StringComparison.Ordinal), @"(mol|g)\s*[·.]?\s*(dm|L|l)\^?-(?:3|1)", m => $"{m.Groups[1].Value}/{(m.Groups[2].Value == "dm" ? "dm3" : "L")}", RegexOptions.CultureInvariant)
        .Replace("litres", "L", StringComparison.Ordinal).Replace("litre", "L", StringComparison.Ordinal).Replace("moles", "mol", StringComparison.Ordinal).Replace("grams", "g", StringComparison.Ordinal);

    /// <summary>A number with this many figures that count: 0.0987, 4.0, 1.5 × 10⁻⁵.</summary>
    internal static string Sig(decimal v, int figures)
    {
        if (v == 0) return "0";
        double size = Math.Abs((double)v);
        int e = (int)Math.Floor(Math.Log10(size));
        if (Math.Round(size / Math.Pow(10, e), figures - 1, MidpointRounding.AwayFromZero) >= 10) e++;
        if (e is < -4 or >= 6)
        {
            decimal power = 1;
            for (int k = 0; k < Math.Min(Math.Abs(e), 28); k++) power *= 10;
            string body = Math.Round(e < 0 ? v * power : v / power, figures - 1, MidpointRounding.AwayFromZero).ToString("F" + (figures - 1), CultureInfo.InvariantCulture);
            return $"{body} × 10^{(e < 0 ? "−" : "")}{Math.Abs(e)}^";
        }
        int places = figures - 1 - e;
        if (places >= 0) return Math.Round(v, Math.Min(places, 20), MidpointRounding.AwayFromZero).ToString("F" + Math.Min(places, 20), CultureInfo.InvariantCulture);
        decimal ten = (decimal)Math.Pow(10, -places);
        return (Math.Round(v / ten, 0, MidpointRounding.AwayFromZero) * ten).ToString("0", CultureInfo.InvariantCulture);
    }

    internal static int FiguresOf(string number)
    {
        string digits = Regex.Replace(number, @"\s*[x×].*$", "", RegexOptions.CultureInvariant).Replace(".", "", StringComparison.Ordinal).TrimStart('0');
        return Math.Max(1, digits.Length);
    }

    internal static IEnumerable<string?> Species(ChemistryAmounts? a) => a is null ? Array.Empty<string?>() : (a.Given ?? new()).Append(a.Find).Where(t => t is not null).Select(t => Units_(t!).Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault());

    private static readonly Dictionary<string, string> Asking = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mass"] = "g", ["moles"] = "mol", ["mol"] = "mol", ["amount"] = "mol", ["concentration"] = "mol/dm3", ["volume"] = "dm3", ["particles"] = "particles", ["molecules"] = "molecules", ["molar mass"] = "g/mol",
    };

    internal static (Worked? Made, string? Problem) Solve(ChemistryAmounts a, int? round)
    {
        try { return Work(a, round); }
        catch (OverflowException) { return (null, "amounts: the numbers are too large or too small to work with: check their powers of ten."); }
    }

    private static (Worked? Made, string? Problem) Work(ChemistryAmounts a, int? round)
    {
        (Worked?, string?) No(string why) => (null, "amounts: " + why);
        ChemicalEquation? eq = null;
        if (a.Equation is not null)
        {
            if (ChemicalEquation.Problem(a.Equation) is { } bad) return No(bad);
            eq = ChemicalEquation.Parse(a.Equation);
            if (eq.Uneven().Count > 0) return No($"the equation does not balance: {EquationView.Unevenness(eq)}{(eq.Balanced().Numbers is { } right ? $". Balanced it is {eq.Short(right)}" : "")}.");
        }
        // What is known.
        var known = new List<Given>();
        foreach (var text in a.Given)
        {
            var m = Regex.Match(Units_(text.Trim()), @"^(?<n>\d+(?:\.\d+)?|\.\d+)(?:\s*[x×]\s*10\^?(?<e>-?\d+))?\s*(?<u>[A-Za-z]+3?(?:/[A-Za-z]+3?)?)\s+(?:of\s+)?(?<f>\S+)$", RegexOptions.CultureInvariant);
            if (!m.Success) return No($"\"{text}\" is not a number, a unit and a substance: write \"2.4 g Mg\" or \"0.100 mol/dm3 HCl\".");
            if (!Units.TryGetValue(m.Groups["u"].Value, out var unit) || unit.What == What.MolarMass) return No($"\"{text}\": the unit \"{m.Groups["u"].Value}\" is not known here: use mg, g, kg, mol, cm3, dm3, mL, L, mol/dm3, mol/L or g/dm3.");
            if (ChemicalFormula.Problem(m.Groups["f"].Value) is { } wrong) return No(wrong);
            if (ChemicalFormula.Parse(m.Groups["f"].Value).Electron) return No($"\"{text}\": amounts are worked out for atoms, molecules and ions, not for electrons.");
            var f = ChemicalFormula.Parse(m.Groups["f"].Value);
            decimal value = decimal.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture);
            int power = m.Groups["e"].Success ? int.Parse(m.Groups["e"].Value, CultureInfo.InvariantCulture) : 0;
            if (Math.Abs(power) > 26) return No($"\"{text}\" is too large or too small.");
            if (power != 0) value *= (decimal)Math.Pow(10, power);
            if (value <= 0) return No($"\"{text}\": an amount is more than 0.");
            known.Add(new Given(unit.What, value * unit.By, m.Groups["n"].Value + (power != 0 ? $" × 10^{(power < 0 ? "−" : "")}{Math.Abs(power)}^" : ""), FiguresOf(m.Groups["n"].Value), unit, f, Key(f)));
        }
        // What is asked for.
        string find = Units_(a.Find.Trim());
        var ask = Regex.Match(find, @"^(?:(?<w>molar mass|[A-Za-z]+)\s+of\s+|(?<u>[A-Za-z]+3?(?:/[A-Za-z]+3?)?)\s+)(?<f>\S+)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        if (!ask.Success) return No(a.Find.Length == 0 ? "say what to work out in \"find\": \"g MgO\", \"mol NaOH\" or \"mol/dm3 NaOH\"." : $"\"find\": \"{a.Find}\" is not a unit and a substance: write \"g MgO\", \"mol NaOH\" or \"mol/dm3 NaOH\".");
        string asked = ask.Groups["u"].Success ? ask.Groups["u"].Value : Asking.GetValueOrDefault(ask.Groups["w"].Value) ?? ask.Groups["w"].Value;
        bool litres = known.Any(g => g.Unit.Shown.Contains('L', StringComparison.Ordinal));
        if (litres && !ask.Groups["u"].Success) asked = asked switch { "dm3" => "L", "mol/dm3" => "mol/L", _ => asked };
        if (!Units.TryGetValue(asked, out var want)) return No($"\"find\": the unit \"{asked}\" is not known here: use g, mol, dm3, cm3, mol/dm3, g/dm3, g/mol or particles.");
        if (ChemicalFormula.Problem(ask.Groups["f"].Value) is { } wrongOne) return No(wrongOne);
        if (ChemicalFormula.Parse(ask.Groups["f"].Value).Electron) return No($"\"{a.Find}\": amounts are worked out for atoms, molecules and ions, not for electrons.");
        var target = ChemicalFormula.Parse(ask.Groups["f"].Value);
        string goal = Key(target);
        if (eq is not null)
            foreach (var key in known.Select(g => g.Key).Append(goal).Distinct())
                if (eq.Terms.All(t => Key(t.Formula) != key)) return No($"{ChemicalFormula.Parse(key).Shown} is not in the equation {eq.Shown}.");
        int figures = Math.Clamp(a.Figures ?? (known.Count == 0 ? 5 : known.Min(g => g.Figures)), a.Figures is null ? 2 : 1, 8), inner = Math.Max(3, figures + 1);
        string litre = litres || want.Shown.Contains('L', StringComparison.Ordinal) ? "L" : "dm^3^", perLitre = "mol/" + litre;
        decimal molar = a.GasVolume ?? 24.0m;
        if (molar is < 10 or > 60) return No($"\"gasVolume\" is the volume of one mole of gas in dm³ (24.0 at room temperature, 22.4 at 0 °C), not {N(molar)}.");
        var lines = new List<Line>();
        var masses = new Dictionary<string, decimal>();
        static string N(decimal v) => v.ToString(CultureInfo.InvariantCulture);
        static string Name(string key) => ChemicalFormula.Parse(key).Marked;
        decimal MassOf(string key)
        {
            if (masses.TryGetValue(key, out var had)) return had;
            var (rows, sum) = FormulaView.MassOf(ChemicalFormula.Parse(key), round);
            string parts = string.Join(" + ", rows.Select(r => (r.Count > 1 ? $"{r.Count} × " : "") + r.Mass));
            // One atom of one element: its mass is looked up, there is nothing to add.
            string total = rows.Count == 1 && rows[0].Count == 1 ? rows[0].Mass : sum;
            lines.Add(new Line($"Molar mass of {Name(key)}", "", rows.Count == 1 && rows[0].Count == 1 ? $"from the periodic table: {rows[0].Element.Name.ToLowerInvariant()}" : parts, total + " g/mol"));
            return masses[key] = decimal.Parse(total, CultureInfo.InvariantCulture);
        }
        string M(string key) => (FormulaView.MassOf(ChemicalFormula.Parse(key), round) is var (rows, sum) && rows.Count == 1 && rows[0].Count == 1 ? rows[0].Mass : sum) + " g/mol";
        string knownText = string.Join(", ", known.Select(g => $"{g.Text} {g.Unit.Shown} {Name(g.Key)}"));
        if (want.What == What.MolarMass)
        {
            decimal only = MassOf(goal);
            return (new Worked(lines, only, lines[^1].Result, $"the molar mass of {Name(goal)}", eq, known.Select(g => g.Text).ToList()), null);
        }
        if (known.Count == 0) return No("say what is known in \"given\": [\"2.4 g Mg\"].");
        if (eq is null && known.Any(g => g.Key != goal)) return No($"{ChemicalFormula.Parse(known.First(g => g.Key != goal).Key).Shown} is known and {ChemicalFormula.Parse(goal).Shown} is asked for: give the reaction between them in \"equation\".");
        Given? One(string key, What what) => known.FirstOrDefault(g => g.Key == key && g.What == what);
        bool Solution(string key) => One(key, What.Concentration) is not null || One(key, What.MassConcentration) is not null || key == goal && want.What is What.Concentration or What.MassConcentration && key == goal;
        foreach (var g in known) if (known.Count(x => x.Key == g.Key && x.What == g.What) > 1) return No($"{ChemicalFormula.Parse(g.Key).Shown} has the same kind of amount twice in \"given\": keep one.");

        // A volume or a mass in the unit it is worked with.
        (string Text, decimal Value) In(Given g)
        {
            if (g.Unit.By == 1) return ($"{g.Text} {g.Unit.Shown}", g.Value);
            string unit = g.What switch { What.Volume => litre, What.Mass => "g", _ => "mol" }, now = Sig(g.Value, g.Figures) + " " + unit;
            string by = g.Unit.By < 1 ? $"÷ 1000" : "× 1000";
            lines.Add(new Line($"{(g.What == What.Volume ? "Volume" : g.What == What.Mass ? "Mass" : "Amount")} of {Name(g.Key)} in {unit}", "", $"{g.Text} {g.Unit.Shown} {by}", now));
            return (now, g.Value);
        }

        // The moles of a substance from what is known of it; null when it does not say.
        (decimal N, string Text)? Moles(string key)
        {
            string of = Name(key);
            (decimal, string) Put(string title, string rule, string numbers, decimal value)
            {
                string shown = Sig(value, inner) + " mol";
                lines.Add(new Line(title, rule, numbers, shown));
                return (value, shown);
            }
            if (One(key, What.Moles) is { } n) { var (text, value) = In(n); return (value, text); }
            if (One(key, What.Mass) is { } m)
            {
                var (text, value) = In(m);
                decimal mass = MassOf(key);
                return Put($"Moles of {of}", "n = m ÷ M", $"{text} ÷ {M(key)}", value / mass);
            }
            if (One(key, What.Particles) is { } p) return Put($"Moles of {of}", "n = N ÷ N~A~", $"{p.Text} ÷ (6.022 × 10^23^ per mol)", p.Value / 602200000000000000000000m);
            if (One(key, What.Volume) is not { } v) return null;
            if (One(key, What.Concentration) is { } c)
            {
                var (text, value) = In(v);
                return Put($"Moles of {of}", "n = c × V", $"{c.Text} {c.Unit.Shown} × {text}", c.Value * value);
            }
            if (One(key, What.MassConcentration) is { } mc)
            {
                var (text, value) = In(v);
                decimal grams = mc.Value * value;
                string shown = Sig(grams, inner) + " g";
                lines.Add(new Line($"Mass of {of}", "m = c × V", $"{mc.Text} {mc.Unit.Shown} × {text}", shown));
                decimal mass = MassOf(key);
                return Put($"Moles of {of}", "n = m ÷ M", $"{shown} ÷ {M(key)}", grams / mass);
            }
            if (Solution(key)) return null;
            {
                var (text, value) = In(v);
                return Put($"Moles of {of}, a gas", "n = V ÷ V~m~", $"{text} ÷ {N(molar)} {litre}/mol", value / molar);
            }
        }

        Worked Done(decimal value, string text) => new(lines, value, text, $"{(want.What == What.Mass ? "the mass of" : want.What == What.Volume ? "the volume of" : "the concentration of")} {Name(goal)}", eq, known.Select(g => $"{g.Text} {g.Unit.Shown} {Name(g.Key)}").ToList());
        // Where a mass in each dm³ is known or asked for, the moles are not always needed.
        if (One(goal, What.MassConcentration) is { } each)
        {
            if (want.What == What.Mass && One(goal, What.Volume) is { } vol)
            {
                var (text, value) = In(vol);
                var (made, shown) = Last($"Mass of {Name(goal)}", "m = c × V", $"{each.Text} {each.Unit.Shown} × {text}", each.Value * value);
                return (Done(made, shown), null);
            }
            if (want.What == What.Volume && One(goal, What.Mass) is { } grams)
            {
                var (text, value) = In(grams);
                var (made, shown) = Last($"Volume of the {Name(goal)} solution", "V = m ÷ c", $"{text} ÷ {each.Text} {each.Unit.Shown}", value / each.Value);
                return (Done(made, shown), null);
            }
            if (want.What == What.Concentration)
            {
                decimal mass = MassOf(goal);
                var (made, shown) = Last($"Concentration of {Name(goal)}", "", $"{each.Text} {each.Unit.Shown} ÷ {M(goal)}", each.Value / mass);
                return (Done(made, shown), null);
            }
            if (want.What == What.Volume) return No($"the volume of the {ChemicalFormula.Parse(goal).Shown} solution needs its mass: add it to \"given\".");
        }
        if (want.What == What.MassConcentration)
        {
            if (One(goal, What.Mass) is { } grams && One(goal, What.Volume) is { } vol)
            {
                var (top, value) = In(grams);
                var (text, volume) = In(vol);
                var (made, shown) = Last($"Concentration of {Name(goal)}", "c = m ÷ V", $"{top} ÷ {text}", value / volume);
                return (Done(made, shown), null);
            }
            if (One(goal, What.Concentration) is { } per)
            {
                decimal mass = MassOf(goal);
                var (made, shown) = Last($"Concentration of {Name(goal)}", "", $"{per.Text} {per.Unit.Shown} × {M(goal)}", per.Value * mass);
                return (Done(made, shown), null);
            }
        }
        var direct = Moles(goal);
        (decimal N, string Text) found;
        if (direct is { } own) found = own;
        else
        {
            if (eq is null) return No(Missing());
            var from = new List<(string Key, decimal N, string Text, int Front, bool Left)>();
            foreach (string key in known.Select(g => g.Key).Where(k => k != goal).Distinct())
                if (Moles(key) is { } n) from.Add((key, n.N, n.Text, eq.Terms.First(t => Key(t.Formula) == key).Number, eq.Left.Any(t => Key(t.Formula) == key)));
                else return No($"what is known of {ChemicalFormula.Parse(key).Shown} is not enough for its moles: {(One(key, What.Volume) is null ? "give its volume too" : "give its concentration or its mass too")}.");
            if (from.Count == 0) return No(Missing());
            var use = from[0];
            if (from.Count > 1)
            {
                if (from.Any(f => !f.Left)) return No("give the amounts of substances before the arrow, or of one after it.");
                use = from.OrderBy(f => f.N / f.Front).First();
                lines.Add(new Line("Which runs out first?", "n ÷ number in front", string.Join("; ", from.Select(f => $"{Name(f.Key)}: {f.Text.Replace(" mol", "", StringComparison.Ordinal)} ÷ {f.Front} = {Sig(f.N / f.Front, inner)}")), $"{Name(use.Key)} runs out"));
            }
            int front = eq.Terms.First(t => Key(t.Formula) == goal).Number;
            decimal moles = use.N * front / use.Front;
            string shown = Sig(moles, inner) + " mol";
            lines.Add(new Line($"Moles of {Name(goal)}", $"{use.Front} {Name(use.Key)} : {front} {Name(goal)}", $"{use.Text} × {front} ÷ {use.Front}", shown));
            found = (moles, shown);
        }

        string Missing() => $"{ChemicalFormula.Parse(goal).Shown} cannot be worked out from what is known: give its mass, its moles, or its volume with its concentration{(eq is null ? "" : ", or those of another substance of the equation")}.";
        decimal answer;
        string result;
        (decimal, string) Last(string title, string rule, string numbers, decimal value)
        {
            // In the unit that is asked for.
            string shown = $"{Sig(value / want.By, figures)} {want.Shown}";
            if (want.By == 1) lines.Add(new Line(title, rule, numbers, shown));
            else
            {
                string basic = $"{Sig(value, inner)} {(want.What == What.Volume ? litre : want.What == What.Mass ? "g" : "mol")}";
                lines.Add(new Line(title, rule, numbers, basic));
                lines.Add(new Line($"In {want.Shown}", "", $"{basic} {(want.By < 1 ? "×" : "÷")} 1000", shown));
            }
            return (value / want.By, shown);
        }
        switch (want.What)
        {
            case What.Moles:
                if (lines.Count == 0) return No($"{ChemicalFormula.Parse(goal).Shown} is known in moles already: ask for its mass or another amount.");
                if (want.By == 1)
                {
                    // The last line is the answer: it is rounded as one.
                    result = Sig(found.N, figures) + " mol";
                    lines[^1] = lines[^1] with { Result = result };
                    answer = found.N;
                }
                else (answer, result) = Last($"Moles of {Name(goal)}", "", found.Text, found.N);
                break;
            case What.Mass:
            {
                if (One(goal, What.Mass) is not null) return No($"the mass of {ChemicalFormula.Parse(goal).Shown} is known already: ask for its moles or another amount.");
                decimal mass = MassOf(goal);
                (answer, result) = Last($"Mass of {Name(goal)}", "m = n × M", $"{found.Text} × {M(goal)}", found.N * mass);
                break;
            }
            case What.Particles:
                (answer, result) = Last($"{(want.Shown == "atoms" ? "Atoms" : want.Shown == "molecules" ? "Molecules" : "Particles")} of {Name(goal)}", "N = n × N~A~", $"{found.Text} × 6.022 × 10^23^ per mol", found.N * 602200000000000000000000m);
                break;
            case What.Volume when One(goal, What.Concentration) is { } c:
                (answer, result) = Last($"Volume of the {Name(goal)} solution", "V = n ÷ c", $"{found.Text} ÷ {c.Text} {c.Unit.Shown}", found.N / c.Value);
                break;
            case What.Volume:
                if (One(goal, What.Volume) is not null) return No($"the volume of {ChemicalFormula.Parse(goal).Shown} is known already.");
                (answer, result) = Last($"Volume of {Name(goal)}, a gas", "V = n × V~m~", $"{found.Text} × {N(molar)} {litre}/mol", found.N * molar);
                break;
            default:
            {
                if (One(goal, What.Volume) is not { } v) return No($"the concentration of {ChemicalFormula.Parse(goal).Shown} needs the volume of its solution: add it to \"given\" (\"20.0 cm3 {goal}\").");
                var (text, value) = In(v);
                if (want.What == What.Concentration) (answer, result) = Last($"Concentration of {Name(goal)}", "c = n ÷ V", $"{found.Text} ÷ {text}", found.N / value);
                else
                {
                    decimal mass = MassOf(goal), grams = found.N * mass;
                    string shown = Sig(grams, inner) + " g";
                    lines.Add(new Line($"Mass of {Name(goal)}", "m = n × M", $"{found.Text} × {M(goal)}", shown));
                    (answer, result) = Last($"Concentration of {Name(goal)}", "c = m ÷ V", $"{shown} ÷ {text}", grams / value);
                }
                break;
            }
        }
        string what = want.What switch { What.Mass => "the mass of", What.Moles => "the moles of", What.Volume => "the volume of", What.Particles => $"the {want.Shown} of", _ => "the concentration of" };
        return (new Worked(lines, answer, result, $"{what} {Name(goal)}", eq, known.Select(g => $"{g.Text} {g.Unit.Shown} {Name(g.Key)}").ToList()), null);
    }

    public override IEnumerable<string> Problems(Chemistry c)
    {
        if (c.Amounts!.Figures is < 1 or > 6) { yield return "amounts: \"figures\" is 1 to 6."; yield break; }
        var (made, wrong) = Solve(c.Amounts, c.Places);
        if (wrong is not null) { yield return wrong; yield break; }
        if (made!.Lines.Count > 8) yield return "amounts: the working has more than 8 lines: make two scenes of it.";
        foreach (var more in TooMany(c, made.Lines.Count)) yield return more;
    }

    private static string Bare(string marked) => ChemText.Bare(marked);

    public override string? Describe(Chemistry c)
    {
        var made = Solve(c.Amounts!, c.Places).Made!;
        return $"{(made.Known.Count > 0 ? $"From {Bare(List(made.Known))}, " : "")}{(made.Known.Count > 0 ? Bare(made.Asked) : char.ToUpperInvariant(made.Asked[0]) + Bare(made.Asked[1..]))} is worked out line by line{(made.Equation is { } e ? $" with the equation {e.Shown}" : "")}: {string.Join("; ", made.Lines.Select(l => $"{Bare(l.Title).TrimEnd('?')}: {Bare(l.Result)}"))}.";
    }

    public override ScenePlan Plan(Chemistry c, PlanInput input)
    {
        var made = Solve(c.Amounts!, c.Places).Made!;
        bool tall = input.Tall;
        var sheet = tall ? new FigureSheet(900, 1130) : new FigureSheet();
        double y = tall ? 60 : 52;
        if (made.Equation is { } e)
        {
            var row = EquationView.Set(sheet, e, e.Numbers, e.Numbers, y + 10, sheet.Width - 80, tall ? 50 : 60, 30);
            y = row.Bottom + (tall ? 40 : 26);
        }
        Words(sheet, sheet.Width / 2, y, sheet.Width - 60, made.Known.Count > 0 ? $"Known: {string.Join(", ", made.Known)}. Wanted: *{made.Asked}*." : $"Wanted: *{made.Asked}*.", 32, "ink", font: "regular", lines: tall ? 2 : 1);
        y += tall ? 70 : 44;
        int n = made.Lines.Count;
        double high = Math.Min(tall ? 134 : 96, (sheet.Height - y - 14) / n), left = tall ? 40 : 60, right = sheet.Width - left;
        var at = Times(c, input, n, 1.1);
        double wideTitle = 0;
        if (!tall) wideTitle = Math.Clamp(made.Lines.Max(l => ChemText.Width(l.Title, 29, strong: false)) + 30, 260, 470);
        double results = made.Lines.Max(l => ChemText.Width(l.Result, 34)) + 40;
        for (int k = 0; k < n; k++)
        {
            var line = made.Lines[k];
            double t = at[k], mid = y + high * (k + 0.5);
            var plate = sheet.Box(sheet.Width / 2, mid, sheet.Width - left * 2 + 24, high - 10, "", "panel", "accent");
            (plate.Thick, plate.Corner) = (3, 10);
            plate.Show(t, "fade");
            if (k + 1 < n) plate.Paint(at[k + 1], edge: "none", thick: 0);
            string sum = (line.Rule.Length > 0 ? line.Rule + (line.Rule.Contains('=', StringComparison.Ordinal) ? " = " : ":  ") : "") + line.Numbers;
            double fit(double size, double room) => Math.Max(19, Math.Min(size, room / Math.Max(1, ChemText.Width(sum, 1, strong: false)) * 0.98));
            string title = Note(c, k) is { } note ? Plain(note) : line.Title;
            if (tall)
            {
                Words(sheet, left + 6, mid - high * 0.23, right - left, title, 26, "soft", "left", "regular").Show(t + 0.05);
                double room = right - left - results - 20, size = fit(28, room);
                bool two = size < 23;
                Words(sheet, left + 6, mid + high * 0.17, room, sum, two ? 24 : size, "ink", "left", "regular", two ? 2 : 1).Show(t + 0.25);
                Words(sheet, right - 6, mid + high * 0.17, results, (k == n - 1 ? "*" : "") + "= " + line.Result + (k == n - 1 ? "*" : ""), 31, "ink", "right").Show(t + 0.6);
            }
            else
            {
                Words(sheet, left + 10, mid, wideTitle, title, 29, "soft", "left", "regular").Show(t + 0.05);
                double room = right - left - wideTitle - results - 60, size = fit(31, room);
                Words(sheet, left + wideTitle + 24, mid, room + 10, sum, size, "ink", "left", "regular").Show(t + 0.25);
                Words(sheet, right - 10, mid, results, (k == n - 1 ? "*" : "") + "= " + line.Result + (k == n - 1 ? "*" : ""), 34, "ink", "right").Show(t + 0.6);
            }
        }
        return new FigurePlan(sheet) { Steps = at, End = at[^1] + 1.1 };
    }
}
