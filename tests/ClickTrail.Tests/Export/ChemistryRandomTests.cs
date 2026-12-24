using ClickTrail.Core.Video;
using System.Globalization;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Whatever is typed, a chemistry scene is either drawn or says what is wrong: it never breaks.</summary>
public class ChemistryRandomTests
{
    private readonly Random _r = new(7);

    private string Of(string words, int most)
    {
        var all = words.Split('|');
        return string.Concat(Enumerable.Range(0, _r.Next(1, most)).Select(_ => all[_r.Next(all.Length)]));
    }

    private static bool Drawn(Chemistry c)
    {
        var family = new ChemistryFamily();
        var scene = new Scene { Kind = SceneKind.Chemistry, Title = "Chemistry", Narration = "One. Two. Three.", Chemistry = c };
        var wrong = family.Problems(scene).ToList();
        Assert.DoesNotContain(wrong, string.IsNullOrWhiteSpace);
        // All of this is asked of a scene with a mistake in it too, before the mistake is told.
        string? told = family.Describe(scene);
        var plans = new[] { 16.0 / 9, 9.0 / 16 }.Select(aspect => family.Plan(scene, new PlanInput(Array.Empty<TimedWord>(), new double[] { 0, 2, 4 }, 6, null, aspect))).ToList();
        _ = family.Words(scene).ToList();
        _ = c.Species().ToList();
        if (wrong.Count > 0) return false;
        Assert.False(string.IsNullOrWhiteSpace(told));
        Assert.All(plans, plan => Assert.True(plan.End > 0));
        return true;
    }

    private void Try(int times, int least, Func<Chemistry> make)
    {
        int drawn = 0;
        for (int k = 0; k < times; k++)
        {
            var c = make();
            try { if (Drawn(c)) drawn++; }
            catch (Exception ex) { Assert.Fail($"{c.Formula}{c.Equation}{c.Atom}{c.Bond}{c.Orbitals}{c.Structure} {string.Join("; ", c.Steps.SelectMany(s => s.Arrows))}{string.Join("; ", c.Amounts?.Given ?? new())} {c.Amounts?.Find}: {ex.GetType().Name}: {ex.Message}"); }
        }
        // Enough of them are right for the pictures to be tried too.
        Assert.True(drawn >= least, $"only {drawn} of {times} were drawn");
    }

    private const string Pieces = "H|O|C|N|Na|Cl|Fe|Cu|S|Al|(|)|[|]|2|3|4|12|^|+|-|2+|.|5|(aq)|(s)|e| |OH|SO4|NH4|^2-|Xx";

    [Fact]
    public void Formulae() => Try(500, 50, () => new Chemistry { Formula = Of(Pieces, 7), Mass = _r.Next(2) == 0 });

    [Fact]
    public void Equations()
    {
        string[] some = { "NaCl", "H2O", "MgO", "Mg", "O2", "HCl", "NaOH", "CO2", "CaCO3", "SO4^2-", "e^-", "H^+", "H2" };
        string Side() => string.Join(" + ", Enumerable.Range(0, _r.Next(1, 4)).Select(_ => (_r.Next(3) == 0 ? "2" : "") + some[_r.Next(some.Length)]));
        Try(300, 0, () => new Chemistry { Equation = Of(Pieces + "| + | -> | <=> | ->[Fe] | ^| v|→|⇌", 12) });
        Try(700, 5, () => new Chemistry { Equation = $"{Side()} -> {Side()}", Balance = true });
    }

    [Fact]
    public void Atoms_ions_and_bonds()
    {
        string Ion() => PeriodicTable.All[_r.Next(118)].Symbol + (_r.Next(2) == 0 ? "" : $"^{_r.Next(1, 9).ToString(CultureInfo.InvariantCulture)}{(_r.Next(3) == 0 ? "-" : "+")}");
        Try(250, 80, () => new Chemistry { Atom = Ion() });
        Try(250, 80, () => new Chemistry { Orbitals = Ion() });
        Try(500, 15, () => new Chemistry { Bond = Of("H|O|C|N|Na|Cl|F|S|P|B|Al|Ca|2|3|4|^+|^-|I|Xe|Be", 5) });
    }

    [Fact]
    public void Structures() => Try(1200, 60, () => new Chemistry
    {
        Structure = Of("C|C|C|C|O|N|c|c|n|1|1|2|3|(|)|(|)|=|#|[OH-]|[NH4+]|.|^|_|R|Br|Cl|[H]|S|P|c1ccccc1|C1CCCCC1|(C)|(=O)|(O)|[N+]|[O-]|F|[C-]|[CH2+]", 10),
        Style = _r.Next(2) == 0 ? "atoms" : null, Groups = _r.Next(2) == 0 ? new() { "all" } : new(),
    });

    [Fact]
    public void Mechanisms() => Try(600, 15, () =>
    {
        string start = new[] { "[OH-].CBr", "C=C.[H]Br", "CC(=O)OC.[OH-]", "c1ccccc1.O=[N+]=O", "N.CC(Cl)C", "[H]CC(Br)C.[OH-]", "C#C.[H][H]" }[_r.Next(7)];
        var g = MolGraph.Parse(start);
        string Place()
        {
            string a = g.Atoms[_r.Next(g.Atoms.Count)].Id;
            if (_r.Next(2) == 0) return a;
            var b = g.Bonds[_r.Next(g.Bonds.Count)];
            return _r.Next(4) == 0 ? $"{a}-{g.Atoms[_r.Next(g.Atoms.Count)].Id}" : $"{g.Atoms[b.A].Id}-{g.Atoms[b.B].Id}";
        }
        return new Chemistry { Structure = start, Style = _r.Next(3) == 0 ? "atoms" : null, Steps = Enumerable.Range(0, _r.Next(1, 3)).Select(_ => new ChemistryStep { Arrows = Enumerable.Range(0, _r.Next(1, 3)).Select(_ => $"{Place()} -> {Place()}").ToList() }).ToList() };
    });

    [Fact]
    public void Amounts_and_energy()
    {
        string[] numbers = { "2.4", "0", "-1", "100", "1e3", "3.0x10^23", "0.00001", "25.0", "abc", "1,5", "99999999999", "0.100" }, units = { "g", "kg", "mg", "mol", "cm3", "dm3", "mL", "L", "mol/dm3", "g/dm3", "mol/L", "atoms", "particles", "g/mol", "stone", "" }, some = { "Mg", "O2", "MgO", "HCl", "CO2", "CaCO3", "e^-" };
        string One(string[] from) => from[_r.Next(from.Length)];
        Try(700, 8, () => new Chemistry { Amounts = new()
        {
            Given = Enumerable.Range(0, _r.Next(0, 4)).Select(_ => $"{One(numbers)} {One(units)} {One(some)}").ToList(), Find = $"{One(units)} {One(some)}",
            Equation = _r.Next(2) == 0 ? "CaCO3 + 2HCl -> CaCl2 + H2O + CO2" : _r.Next(2) == 0 ? "2Mg + O2 -> 2MgO" : null, Figures = _r.Next(4) == 0 ? _r.Next(0, 8) : null, GasVolume = _r.Next(5) == 0 ? _r.Next(-1, 30) : null,
        } });
        Try(200, 40, () => new Chemistry { Energy = new()
        {
            Reactants = _r.Next(2) == 0 ? "N2 + 3H2" : "A + B", Products = _r.Next(2) == 0 ? "2NH3" : "C", Change = _r.Next(3) == 0 ? "exothermic" : $"{(_r.Next(2) == 0 ? "-" : "+")}{_r.Next(0, 500)}{(_r.Next(2) == 0 ? " kJ/mol" : "")}",
            Activation = _r.Next(2) == 0 ? _r.Next(-50, 900).ToString(CultureInfo.InvariantCulture) : null, Catalyst = _r.Next(3) == 0 ? "yes" : _r.Next(2) == 0 ? _r.Next(0, 500).ToString(CultureInfo.InvariantCulture) : null,
        } });
    }
}
