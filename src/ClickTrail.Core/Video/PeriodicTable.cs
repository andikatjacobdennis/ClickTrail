using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>
/// A chemical element. Its mass is the standard relative atomic mass, shortened as printed tables do; in square brackets
/// it is the mass number of a long-lived isotope, for elements that have no standard mass.
/// </summary>
/// <param name="Group">1 to 18; null for the two rows printed under the table.</param>
public sealed record ChemicalElement(int Number, string Symbol, string Name, string Mass, int? Group, int Period, string Family)
{
    /// <summary>The number its mass is worked with.</summary>
    public decimal Weight { get; } = decimal.Parse(Mass.Trim('[', ']'), CultureInfo.InvariantCulture);

    /// <summary>s, p, d or f: the kind of orbital its last electrons go into.</summary>
    public string Block => Number == 2 || Group is 1 or 2 ? "s" : Number is 71 or 103 ? "d" : Group is null ? "f" : Group <= 12 ? "d" : "p";

    /// <summary>Solid, liquid or gas at 25 °C; null when it has not been seen in an amount large enough to say.</summary>
    public string? State => Symbol is "Br" or "Hg" ? "liquid" : Symbol is "H" or "N" or "O" or "F" or "Cl" or "He" or "Ne" or "Ar" or "Kr" or "Xe" or "Rn" ? "gas" : Number > 99 || Symbol is "At" or "Fr" ? null : "solid";

    public bool Metal => Family is not ("non-metal" or "halogen" or "noble gas" or "metalloid" or "not known");
}

/// <summary>The electrons in one kind of orbital: 3d with 5 in it.</summary>
/// <param name="Kind">0 for s, 1 for p, 2 for d, 3 for f.</param>
public readonly record struct Subshell(int Shell, int Kind, int Electrons)
{
    public string Name => Shell.ToString(CultureInfo.InvariantCulture) + "spdf"[Kind];
    /// <summary>How many boxes (orbitals) it has; each holds two electrons.</summary>
    public int Boxes => Kind * 2 + 1;
}

/// <summary>The 118 elements, and how the electrons of each are arranged.</summary>
public static class PeriodicTable
{
    /// <summary>The elements a period ends with.</summary>
    private static readonly int[] NobleGases = { 2, 10, 18, 36, 54, 86, 118 };

    // Symbol, name, mass: from 1 on.
    private const string Data = """
        H Hydrogen 1.008; He Helium 4.0026; Li Lithium 6.94; Be Beryllium 9.0122; B Boron 10.81; C Carbon 12.011; N Nitrogen 14.007; O Oxygen 15.999; F Fluorine 18.998; Ne Neon 20.180;
        Na Sodium 22.990; Mg Magnesium 24.305; Al Aluminium 26.982; Si Silicon 28.085; P Phosphorus 30.974; S Sulfur 32.06; Cl Chlorine 35.45; Ar Argon 39.95; K Potassium 39.098; Ca Calcium 40.078;
        Sc Scandium 44.956; Ti Titanium 47.867; V Vanadium 50.942; Cr Chromium 51.996; Mn Manganese 54.938; Fe Iron 55.845; Co Cobalt 58.933; Ni Nickel 58.693; Cu Copper 63.546; Zn Zinc 65.38;
        Ga Gallium 69.723; Ge Germanium 72.630; As Arsenic 74.922; Se Selenium 78.971; Br Bromine 79.904; Kr Krypton 83.798; Rb Rubidium 85.468; Sr Strontium 87.62; Y Yttrium 88.906; Zr Zirconium 91.222;
        Nb Niobium 92.906; Mo Molybdenum 95.95; Tc Technetium [97]; Ru Ruthenium 101.07; Rh Rhodium 102.91; Pd Palladium 106.42; Ag Silver 107.87; Cd Cadmium 112.41; In Indium 114.82; Sn Tin 118.71;
        Sb Antimony 121.76; Te Tellurium 127.60; I Iodine 126.90; Xe Xenon 131.29; Cs Caesium 132.91; Ba Barium 137.33; La Lanthanum 138.91; Ce Cerium 140.12; Pr Praseodymium 140.91; Nd Neodymium 144.24;
        Pm Promethium [145]; Sm Samarium 150.36; Eu Europium 151.96; Gd Gadolinium 157.25; Tb Terbium 158.93; Dy Dysprosium 162.50; Ho Holmium 164.93; Er Erbium 167.26; Tm Thulium 168.93; Yb Ytterbium 173.05;
        Lu Lutetium 174.97; Hf Hafnium 178.49; Ta Tantalum 180.95; W Tungsten 183.84; Re Rhenium 186.21; Os Osmium 190.23; Ir Iridium 192.22; Pt Platinum 195.08; Au Gold 196.97; Hg Mercury 200.59;
        Tl Thallium 204.38; Pb Lead 207.2; Bi Bismuth 208.98; Po Polonium [209]; At Astatine [210]; Rn Radon [222]; Fr Francium [223]; Ra Radium [226]; Ac Actinium [227]; Th Thorium 232.04;
        Pa Protactinium 231.04; U Uranium 238.03; Np Neptunium [237]; Pu Plutonium [244]; Am Americium [243]; Cm Curium [247]; Bk Berkelium [247]; Cf Californium [251]; Es Einsteinium [252]; Fm Fermium [257];
        Md Mendelevium [258]; No Nobelium [259]; Lr Lawrencium [262]; Rf Rutherfordium [267]; Db Dubnium [268]; Sg Seaborgium [269]; Bh Bohrium [270]; Hs Hassium [269]; Mt Meitnerium [277]; Ds Darmstadtium [281];
        Rg Roentgenium [282]; Cn Copernicium [285]; Nh Nihonium [286]; Fl Flerovium [290]; Mc Moscovium [290]; Lv Livermorium [293]; Ts Tennessine [294]; Og Oganesson [294]
        """;

    public static IReadOnlyList<ChemicalElement> All { get; } = Data.Split(';').Select((entry, i) =>
    {
        var p = entry.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var (group, period) = PlaceOf(i + 1);
        return new ChemicalElement(i + 1, p[0], p[1], p[2], group, period, FamilyOf(i + 1, group));
    }).ToList();

    private static readonly Dictionary<string, ChemicalElement> BySymbol = All.ToDictionary(e => e.Symbol, StringComparer.Ordinal);

    public static ChemicalElement? Of(string symbol) => BySymbol.GetValueOrDefault(symbol);

    /// <summary>The most electrons an atom loses in chemistry: those it has outside the noble gas before it.</summary>
    public static int Loses(ChemicalElement e) => e.Number - NobleGases.LastOrDefault(n => n < e.Number);

    /// <summary>The most electrons an atom takes in: what is missing to the noble gas after it, for the elements that do so.</summary>
    public static int Takes(ChemicalElement e) => e.Symbol == "H" ? 1 : e.Group is { } g and >= 14 and <= 17 && !e.Metal ? 18 - g : 0;

    /// <summary>What an ion of one atom is called: "sodium ion", "chloride ion", "iron(III) ion".</summary>
    public static string IonName(ChemicalElement e, int charge)
    {
        string name = e.Name.ToLowerInvariant();
        if (charge < 0)
            return (e.Symbol switch
            {
                "H" => "hydride", "B" => "boride", "C" => "carbide", "N" => "nitride", "O" => "oxide", "F" => "fluoride", "Si" => "silicide", "P" => "phosphide", "S" => "sulfide", "Cl" => "chloride",
                "Ge" => "germanide", "As" => "arsenide", "Se" => "selenide", "Br" => "bromide", "Sb" => "antimonide", "Te" => "telluride", "I" => "iodide", "At" => "astatide", "Ts" => "tennesside", _ => name,
            }) + " ion";
        // Metals that make ions of more than one charge have it in their name.
        bool several = e.Group is >= 4 and <= 11 && e.Symbol != "Ag" || e.Symbol is "Hg" or "In" or "Tl" or "Ge" or "Sn" or "Pb" or "Sb" or "Bi" or "Po" || e.Number is >= 58 and <= 71 or >= 90 and <= 103;
        return $"{name}{(several && charge is >= 1 and <= 8 ? $"({new[] { "I", "II", "III", "IV", "V", "VI", "VII", "VIII" }[charge - 1]})" : "")} ion";
    }

    /// <summary>An element by its symbol, its name or its number.</summary>
    public static ChemicalElement? Find(string? text)
    {
        text = text?.Trim() ?? "";
        return Of(text) ?? All.FirstOrDefault(e => e.Name.Equals(text, StringComparison.OrdinalIgnoreCase) || e.Number.ToString(CultureInfo.InvariantCulture) == text)
            ?? (text.ToLowerInvariant() switch { "aluminum" => Of("Al"), "sulphur" => Of("S"), "cesium" => Of("Cs"), _ => null });
    }


    private static (int? Group, int Period) PlaceOf(int number)
    {
        int period = Array.FindIndex(NobleGases, n => number <= n) + 1, along = number - (period == 1 ? 0 : NobleGases[period - 2]);
        return (period switch
        {
            1 => number == 1 ? 1 : 18,
            2 or 3 => along <= 2 ? along : along + 10,
            4 or 5 => along,
            _ => along <= 2 ? along : along <= 17 ? null : along - 14,
        }, period);
    }

    /// <summary>The families that can be lit in the table, as they are named there.</summary>
    public static readonly IReadOnlyList<string> Families = new[]
    {
        "alkali metal", "alkaline earth metal", "transition metal", "other metal", "metalloid", "non-metal", "halogen", "noble gas", "lanthanide", "actinide", "not known",
    };

    private static string FamilyOf(int number, int? group) => number switch
    {
        1 or 6 or 7 or 8 or 15 or 16 or 34 => "non-metal",
        5 or 14 or 32 or 33 or 51 or 52 => "metalloid",
        >= 57 and <= 71 => "lanthanide",
        >= 89 and <= 103 => "actinide",
        >= 109 => "not known",
        _ => group switch { 1 => "alkali metal", 2 => "alkaline earth metal", >= 3 and <= 11 => "transition metal", 17 => "halogen", 18 => "noble gas", _ => "other metal" },
    };

    // ------------------------------------------------------------------------------------------------ electrons

    /// <summary>The order in which orbitals are filled.</summary>
    internal static readonly IReadOnlyList<(int Shell, int Kind)> Filling = new[]
    {
        (1, 0), (2, 0), (2, 1), (3, 0), (3, 1), (4, 0), (3, 2), (4, 1), (5, 0), (4, 2), (5, 1), (6, 0), (4, 3), (5, 2), (6, 1), (7, 0), (5, 3), (6, 2), (7, 1),
    };

    /// <summary>Elements whose electrons are not where the filling order alone would put them (as measured).</summary>
    private static readonly Dictionary<int, string> Exceptions = new()
    {
        [24] = "3d5 4s1", [29] = "3d10 4s1", [41] = "4d4 5s1", [42] = "4d5 5s1", [44] = "4d7 5s1", [45] = "4d8 5s1", [46] = "4d10 5s0", [47] = "4d10 5s1", [57] = "4f0 5d1", [58] = "4f1 5d1",
        [64] = "4f7 5d1", [78] = "5d9 6s1", [79] = "5d10 6s1", [89] = "5f0 6d1", [90] = "5f0 6d2", [91] = "5f2 6d1", [92] = "5f3 6d1", [93] = "5f4 6d1", [96] = "5f7 6d1", [103] = "6d0 7p1",
    };

    /// <summary>The electrons as the filling order alone puts them.</summary>
    public static IReadOnlyList<Subshell> Filled(int electrons)
    {
        var made = new List<Subshell>();
        foreach (var (shell, kind) in Filling)
        {
            if (electrons <= 0) break;
            int here = Math.Min(electrons, (kind * 2 + 1) * 2);
            made.Add(new Subshell(shell, kind, here));
            electrons -= here;
        }
        return made;
    }

    /// <summary>
    /// The electrons of an atom, or of an ion: electrons are lost from the outermost shell first (so iron(II) has lost its
    /// two 4s electrons), and gained where the next one goes.
    /// </summary>
    public static IReadOnlyList<Subshell> Electrons(ChemicalElement e, int charge = 0)
    {
        var at = Filled(e.Number).ToDictionary(s => (s.Shell, s.Kind), s => s.Electrons);
        if (Exceptions.TryGetValue(e.Number, out var real))
            foreach (var one in real.Split(' ')) at[(one[0] - '0', "spdf".IndexOf(one[1], StringComparison.Ordinal))] = int.Parse(one[2..], CultureInfo.InvariantCulture);
        // An ion loses the electrons outside the noble gas before it first, those of the highest shell first: iron 4s before 3d, uranium 7s, 6d and then 5f.
        var core = Filled(NobleGases.LastOrDefault(n => n < e.Number)).Select(s => (s.Shell, s.Kind)).ToHashSet();
        for (int k = 0; k < charge && at.Any(x => x.Value > 0); k++)
        {
            var outer = at.Where(x => x.Value > 0).Select(x => x.Key).OrderBy(core.Contains).ThenByDescending(x => x.Item1).ThenByDescending(x => x.Item2).First();
            at[outer]--;
        }
        for (int k = 0; k < -charge; k++)
        {
            var next = Filling.First(f => at.GetValueOrDefault(f) < (f.Kind * 2 + 1) * 2);
            at[next] = at.GetValueOrDefault(next) + 1;
        }
        return Filling.Where(f => at.GetValueOrDefault(f) > 0).Select(f => new Subshell(f.Shell, f.Kind, at[f])).ToList();
    }

    /// <summary>How many electrons each shell holds, from the inside out: sodium is 2, 8, 1.</summary>
    public static IReadOnlyList<int> Shells(ChemicalElement e, int charge = 0)
    {
        var electrons = Electrons(e, charge);
        return electrons.Count == 0 ? Array.Empty<int>() : Enumerable.Range(1, electrons.Max(s => s.Shell)).Select(n => electrons.Where(s => s.Shell == n).Sum(s => s.Electrons)).ToList();
    }

    /// <summary>
    /// The arrangement as it is written: "1s² 2s² 2p⁶ 3s¹", or from the noble gas before it, "[Ne] 3s¹". Shells stand in
    /// order, as printed tables have them (3d before 4s).
    /// </summary>
    public static string Written(IReadOnlyList<Subshell> electrons, bool shorter = false, Func<int, string>? power = null)
    {
        power ??= n => string.Concat(n.ToString(CultureInfo.InvariantCulture).Select(c => "⁰¹²³⁴⁵⁶⁷⁸⁹"[c - '0']));
        var left = electrons.OrderBy(s => s.Shell).ThenBy(s => s.Kind).ToList();
        string core = "";
        if (shorter)
            foreach (int gas in NobleGases.Reverse())
            {
                var full = Filled(gas);
                if (full.Sum(s => s.Electrons) >= electrons.Sum(s => s.Electrons) || !full.All(f => electrons.Contains(f))) continue;
                (core, left) = ($"[{All[gas - 1].Symbol}] ", left.Where(s => !full.Contains(s)).ToList());
                break;
            }
        return (core + string.Join(" ", left.Select(s => s.Name + power(s.Electrons)))).Trim();
    }

    /// <summary>How many electrons are in the outer shell: those that make bonds, for the elements of groups 1, 2 and 13 to 18.</summary>
    public static int Outer(ChemicalElement e) => e.Symbol == "He" ? 2 : e.Group is { } g ? g <= 2 ? g : g >= 13 ? g - 10 : Shells(e)[^1] : 2;
}
