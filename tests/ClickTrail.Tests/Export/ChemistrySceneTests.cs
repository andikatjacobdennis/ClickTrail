using System.Globalization;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Chemistry: what the scenes work out is held against known tables and values worked out by hand.</summary>
public sealed partial class ChemistrySceneTests
{
    private static string Scene(string part, string narration = "One. Two. Three. Four. Five. Six. Seven. Eight.") =>
        $$"""{ "kind": "chemistry", "title": "Chemistry", "narration": "{{narration}}", "chemistry": {{part}} }""";

    private static IReadOnlyList<Figure> On(FigurePlan plan, double t) => plan.Sheet.Figures.Where(f => f.At(t).Opacity > 0.5).ToList();
    private static string Text(FigurePlan plan, double t) => string.Join("|", On(plan, t).Select(f => f.At(t).Text).Select(x => x.Share >= 0.5 ? x.To : x.From).Where(x => x.Length > 0));

    private static void Wrong(string part, params string[] says) { foreach (var one in says) FamilyCheck.Wrong(Scene(part), one); }

    // ------------------------------------------------------------------------------------------------ the short notation

    [Theory]
    // formula, atoms, charge, as a caption shows it, molar mass by hand (standard masses)
    [InlineData("H2O", "H2 O1", 0, "H₂O", "18.015")]
    [InlineData("CO2", "C1 O2", 0, "CO₂", "44.009")]
    [InlineData("NaCl", "Na1 Cl1", 0, "NaCl", "58.44")]
    [InlineData("NaCl(aq)", "Na1 Cl1", 0, "NaCl(aq)", "58.44")]
    [InlineData("SO4^2-", "S1 O4", -2, "SO₄²⁻", "96.056")]
    [InlineData("Fe^3+", "Fe1", 3, "Fe³⁺", "55.845")]
    [InlineData("CuSO4.5H2O", "Cu1 S1 O9 H10", 0, "CuSO₄·5H₂O", "249.677")]
    [InlineData("Ca(OH)2", "Ca1 O2 H2", 0, "Ca(OH)₂", "74.092")]
    [InlineData("[Cu(NH3)4]^2+", "Cu1 N4 H12", 2, "[Cu(NH₃)₄]²⁺", "131.67")]
    [InlineData("C6H12O6", "C6 H12 O6", 0, "C₆H₁₂O₆", "180.156")]
    [InlineData("C12H22O11", "C12 H22 O11", 0, "C₁₂H₂₂O₁₁", "342.297")]
    [InlineData("H2SO4", "H2 S1 O4", 0, "H₂SO₄", "98.072")]
    [InlineData("Al2(SO4)3", "Al2 S3 O12", 0, "Al₂(SO₄)₃", "342.132")]
    [InlineData("(NH4)2SO4", "N2 H8 S1 O4", 0, "(NH₄)₂SO₄", "132.134")]
    [InlineData("K2Cr2O7", "K2 Cr2 O7", 0, "K₂Cr₂O₇", "294.181")]
    [InlineData("KMnO4", "K1 Mn1 O4", 0, "KMnO₄", "158.032")]
    [InlineData("NH4+", "N1 H4", 1, "NH₄⁺", "18.039")]
    [InlineData("NO3-", "N1 O3", -1, "NO₃⁻", "62.004")]
    [InlineData("OH^-", "O1 H1", -1, "OH⁻", "17.007")]
    [InlineData("Na+", "Na1", 1, "Na⁺", "22.990")]
    [InlineData("H₂O", "H2 O1", 0, "H₂O", "18.015")]
    [InlineData("SO₄²⁻", "S1 O4", -2, "SO₄²⁻", "96.056")]
    [InlineData("PO4^{3-}", "P1 O4", -3, "PO₄³⁻", "94.970")]
    [InlineData("Na2CO3.10H2O", "Na2 C1 O13 H20", 0, "Na₂CO₃·10H₂O", "286.138")]
    [InlineData("MgSO4·7H2O", "Mg1 S1 O11 H14", 0, "MgSO₄·7H₂O", "246.466")]
    [InlineData("Mg(NO3)2", "Mg1 N2 O6", 0, "Mg(NO₃)₂", "148.313")]
    [InlineData("CH3COOH", "C2 H4 O2", 0, "CH₃COOH", "60.052")]
    [InlineData("CH3(CH2)4COOH", "C6 H12 O2", 0, "CH₃(CH₂)₄COOH", "116.160")]
    [InlineData("[Fe(CN)6]^4-", "Fe1 C6 N6", -4, "[Fe(CN)₆]⁴⁻", "211.953")]
    [InlineData("K4[Fe(CN)6]", "K4 Fe1 C6 N6", 0, "K₄[Fe(CN)₆]", "368.345")]
    [InlineData("Ca3(PO4)2", "Ca3 P2 O8", 0, "Ca₃(PO₄)₂", "310.174")]
    [InlineData("Pb(NO3)2", "Pb1 N2 O6", 0, "Pb(NO₃)₂", "331.208")]
    [InlineData("C60", "C60", 0, "C₆₀", "720.660")]
    [InlineData("Hg2^2+", "Hg2", 2, "Hg₂²⁺", "401.18")]
    [InlineData("Al2Si2O5(OH)4", "Al2 Si2 O9 H4", 0, "Al₂Si₂O₅(OH)₄", "258.157")]
    public void A_formula_is_read_counted_weighed_and_written(string text, string atoms, int charge, string shown, string mass)
    {
        var f = ChemicalFormula.Parse(text);
        Assert.Equal(atoms, string.Join(" ", f.Atoms.Select(a => a.Element.Symbol + a.Count)));
        Assert.Equal(charge, f.Charge);
        Assert.Equal(shown, f.Shown);
        Assert.Equal(decimal.Parse(mass, CultureInfo.InvariantCulture), f.Mass());
        // What it writes reads as the same formula again, in the short notation and in small figures.
        Assert.Equal(f.Shown, ChemicalFormula.Parse(f.Short).Shown);
        Assert.Equal(f.Short, ChemicalFormula.Parse(f.Shown).Short);
        Assert.Null(MathNotation.Problem("\\ce{" + text.Replace("₂", "2").Replace("₄", "4").Replace("²⁻", "^{2-}") + "}"));
    }

    [Theory]
    [InlineData("Xx2", "there is no element Xx")]
    [InlineData("NACL", "did you mean Na?")]
    [InlineData("NaCL", "did you mean Cl?")]
    [InlineData("Nacl", "write Cl")]
    [InlineData("nacl", "write Na")]
    [InlineData("Fe^+3", "write Fe^3+")]
    [InlineData("SO4^-2", "write SO4^2-")]
    [InlineData("Fe3+", "Fe^3+")]
    [InlineData("Fe+3", "write Fe^3+")]
    [InlineData("SO4-2", "write SO4^2-")]
    [InlineData("Na+1", "write Na^+")]
    [InlineData("NaCl+H2O", "has a space on both sides")]
    [InlineData("SO42-", "SO4^2-")]
    [InlineData("SO4^2", "a charge needs its sign")]
    [InlineData("SO4^", "a charge goes after")]
    [InlineData("SO4^2x", "is not a charge")]
    [InlineData("Ca(OH2", "is not closed")]
    [InlineData("CaOH)2", "was not opened")]
    [InlineData("Ca()2", "nothing in the brackets")]
    [InlineData("2H2O", "has nothing before it to count")]
    [InlineData("H02", "is not a number of atoms")]
    [InlineData("H2O?", "does not belong in a formula")]
    [InlineData("CuSO4.", "goes on after the dot")]
    [InlineData("", "is empty")]
    public void A_formula_written_wrongly_is_told_with_what_to_write(string text, string says) => Assert.Contains(says, ChemicalFormula.Problem(text));

    // ------------------------------------------------------------------------------------------------ equations

    [Theory]
    [InlineData("H2 + O2 -> H2O", "2 1 2")]
    [InlineData("CH4 + O2 -> CO2 + H2O", "1 2 1 2")]
    [InlineData("C2H6 + O2 -> CO2 + H2O", "2 7 4 6")]
    [InlineData("C3H8 + O2 -> CO2 + H2O", "1 5 3 4")]
    [InlineData("C8H18 + O2 -> CO2 + H2O", "2 25 16 18")]
    [InlineData("C2H5OH + O2 -> CO2 + H2O", "1 3 2 3")]
    [InlineData("C6H12O6 + O2 -> CO2 + H2O", "1 6 6 6")]
    [InlineData("CO2 + H2O -> C6H12O6 + O2", "6 6 1 6")]
    [InlineData("N2 + H2 <=> NH3", "1 3 2")]
    [InlineData("NH3 + O2 -> NO + H2O", "4 5 4 6")]
    [InlineData("Fe + O2 -> Fe2O3", "4 3 2")]
    [InlineData("Fe2O3 + CO -> Fe + CO2", "1 3 2 3")]
    [InlineData("Fe2O3 + Al -> Al2O3 + Fe", "1 2 1 2")]
    [InlineData("Al + O2 -> Al2O3", "4 3 2")]
    [InlineData("Al + HCl -> AlCl3 + H2", "2 6 2 3")]
    [InlineData("Mg + HCl -> MgCl2 + H2", "1 2 1 1")]
    [InlineData("Na + H2O -> NaOH + H2", "2 2 2 1")]
    [InlineData("CaCO3 ->[heat] CaO + CO2", "1 1 1")]
    [InlineData("CaCO3 + HCl -> CaCl2 + H2O + CO2", "1 2 1 1 1")]
    [InlineData("Al2(SO4)3 + NaOH -> Al(OH)3 + Na2SO4", "1 6 2 3")]
    [InlineData("Ca(OH)2 + H3PO4 -> Ca3(PO4)2 + H2O", "3 2 1 6")]
    [InlineData("H2SO4 + NaOH -> Na2SO4 + H2O", "1 2 1 2")]
    [InlineData("KClO3 -> KCl + O2", "2 2 3")]
    [InlineData("H2O2 -> H2O + O2", "2 2 1")]
    [InlineData("KMnO4 + HCl -> KCl + MnCl2 + H2O + Cl2", "2 16 2 2 8 5")]
    [InlineData("K2Cr2O7 + HCl -> KCl + CrCl3 + H2O + Cl2", "1 14 2 2 7 3")]
    [InlineData("Cu + HNO3 -> Cu(NO3)2 + NO + H2O", "3 8 3 2 4")]
    [InlineData("Pb(NO3)2 + KI -> PbI2 + KNO3", "1 2 1 2")]
    [InlineData("FeS2 + O2 -> Fe2O3 + SO2", "4 11 2 8")]
    [InlineData("P4 + O2 -> P4O10", "1 5 1")]
    [InlineData("CuSO4.5H2O -> CuSO4 + H2O", "1 1 5")]
    [InlineData("(NH4)2Cr2O7 -> N2 + Cr2O3 + H2O", "1 1 1 4")]
    [InlineData("SiCl4 + H2O -> SiO2 + HCl", "1 2 1 4")]
    // with ions
    [InlineData("Ag+ + Cl- -> AgCl", "1 1 1")]
    [InlineData("Cu + Ag+ -> Cu^2+ + Ag", "1 2 1 2")]
    [InlineData("Al + Cu^2+ -> Al^3+ + Cu", "2 3 2 3")]
    [InlineData("MnO4^- + Fe^2+ + H^+ -> Mn^2+ + Fe^3+ + H2O", "1 5 8 1 5 4")]
    [InlineData("Cr2O7^2- + Fe^2+ + H^+ -> Cr^3+ + Fe^3+ + H2O", "1 6 14 2 6 7")]
    [InlineData("MnO4^- + C2O4^2- + H^+ -> Mn^2+ + CO2 + H2O", "2 5 16 2 10 8")]
    [InlineData("S2O3^2- + I2 -> S4O6^2- + I^-", "2 1 1 2")]
    [InlineData("MnO4^- + H^+ + e^- -> Mn^2+ + H2O", "1 8 5 1 4")]
    [InlineData("O2 + H2O + e^- -> OH^-", "1 2 4 4")]
    [InlineData("Cl2 + e- -> Cl-", "1 2 2")]
    [InlineData("CO3^2- + H^+ -> CO2 + H2O", "1 2 1 1")]
    [InlineData("Cu^2+ + NH3 -> [Cu(NH3)4]^2+", "1 4 1")]
    [InlineData("K4[Fe(CN)6] + KMnO4 + H2SO4 -> KHSO4 + Fe2(SO4)3 + MnSO4 + HNO3 + CO2 + H2O", "10 122 299 162 5 122 60 60 188")]
    public void An_equation_is_balanced_with_the_smallest_whole_numbers(string text, string numbers)
    {
        var e = ChemicalEquation.Parse(text);
        var (made, why) = e.Balanced();
        Assert.Null(why);
        Assert.Equal(numbers, string.Join(" ", made!));
        Assert.Empty(e.Uneven(made));
        Assert.Empty(ChemicalEquation.Parse(e.Short(made)).Uneven());
        // Put in one at a time they end at the same numbers, each once.
        var working = e.Working(made!);
        Assert.Equal(made!.Count(n => n > 1), working.Count);
        Assert.All(working, w => Assert.Equal(made![w.Term], w.Number));
        Assert.Null(MathNotation.Problem("\\ce{" + text.Replace("Ag+ ", "Ag^+ ") + "}"));
    }

    [Theory]
    [InlineData("H2O -> H2 + N2", "is only")]
    [InlineData("NaCl + O2 -> NaCl", "oxygen (O) is only before the arrow")]
    [InlineData("CO2 -> CO", "no numbers in front make the atoms the same on both sides")]
    [InlineData("Fe^2+ -> Fe^3+", "no numbers in front make the atoms the same on both sides")]
    [InlineData("H2O2 + KMnO4 + H2SO4 -> MnSO4 + K2SO4 + H2O + O2", "more than one set of numbers balances it")]
    [InlineData("CO + CO2 + H2 -> CH4 + H2O", "more than one set of numbers balances it")]
    [InlineData("Al + Cu^2+ -> Al^3+ + Cu^2+", "no numbers in front")]
    public void An_equation_that_cannot_be_balanced_says_why(string text, string why)
    {
        var (made, said) = ChemicalEquation.Parse(text).Balanced();
        Assert.Null(made);
        Assert.Contains(why, said);
    }

    [Theory]
    [InlineData("H2 + O2", "has no arrow")]
    [InlineData("H2 + -> H2O", "a substance is missing")]
    [InlineData("-> H2O", "a substance is missing before the arrow")]
    [InlineData("H2 + O2 ->", "a substance is missing after the arrow")]
    [InlineData("H2 -> H2 -> H2", "more than one arrow")]
    [InlineData("0H2 + O2 -> H2O", "is not a number that can stand in front")]
    [InlineData("H2 + Oo2 -> H2O", "there is no element Oo")]
    public void An_equation_written_wrongly_is_told(string text, string says) => Assert.Contains(says, ChemicalEquation.Problem(text));

    [Fact]
    public void States_signs_and_what_a_reaction_needs_are_read()
    {
        var e = ChemicalEquation.Parse("N2(g) + 3H2(g) <=>[Fe][450 °C, 200 atm] 2NH3(g)");
        Assert.True(e.BothWays);
        Assert.Equal(("Fe", "450 °C, 200 atm"), (e.Over, e.Under));
        Assert.All(e.Terms, t => Assert.Equal("g", t.Formula.State));
        Assert.Equal(e.Short(), ChemicalEquation.Parse(e.Short()).Short());
        e = ChemicalEquation.Parse("CaCO3(s) + 2H+(aq) -> Ca2+(aq) + H2O(l) + CO2(g) ^".Replace("Ca2+", "Ca^2+"));
        Assert.Equal("↑", e.Right[^1].Sign);
        Assert.Empty(e.Uneven());
        e = ChemicalEquation.Parse("Ag+(aq)+Cl-(aq) -> AgCl v");
        Assert.Equal((2, "↓"), (e.Left.Count, e.Right[0].Sign));
        // A bracket after the arrow is a substance when it is one.
        e = ChemicalEquation.Parse("Cu^2+ + 4NH3 -> [Cu(NH3)4]^2+");
        Assert.Equal(("", 2), (e.Over, e.Right[0].Formula.Charge));
        Assert.Equal("Ni", ChemicalEquation.Parse("C2H4 + H2 ->[Ni] C2H6").Over);
    }

    [Fact]
    public void An_unbalanced_equation_is_told_with_its_atoms_and_the_balanced_one()
    {
        Wrong("""{ "equation": "H2 + O2 -> H2O" }""", "oxygen (O): 2 before the arrow and 1 after it", "2H2 + O2 -> 2H2O", "\"balance\": true");
        Wrong("""{ "equation": "Cu + Ag^+ -> Cu^2+ + Ag" }""", "charge: +1 before the arrow and +2 after it");
        Wrong("""{ "equation": "CO2 -> CO", "balance": true }""", "cannot be balanced");
        Wrong("""{ "equation": "Fe+3 + e^- -> Fe+2" }""", "\"3\" is a number with no substance after it", "Fe^3+");
        Wrong("""{ "equation": "Zn + 2H+ -> Zn2+ + H2" }""", "Zn^2+");
        Wrong("""{ "equation": "H2(g) + Cl2 -> 2HCl(g)" }""", "Cl₂ has none");
        Wrong("""{ "formula": "H2O", "balance": true }""", "\"balance\" goes with \"equation\"");
        Wrong("""{ "formula": "H2O", "equation": "H2 -> H2" }""", "one picture at a time");
        Wrong("""{ "formula": "H2O", "steps": [{}, {}, {}] }""", "it has 2 steps");
        Wrong("""{ "formula": "Qq" }""", "there is no element Qq");
        Wrong("""{ "formula": "H2O", "steps": [{ "light": "H" }] }""", "\"light\" is not for \"formula\"");
        Wrong("{ }", "say what it shows");
    }

    // ------------------------------------------------------------------------------------------------ the elements

    /// <summary>The electron arrangements of the 118 elements as they are printed (from the noble gas before each).</summary>
    private const string Known = """
        1s1;1s2;[He] 2s1;[He] 2s2;[He] 2s2 2p1;[He] 2s2 2p2;[He] 2s2 2p3;[He] 2s2 2p4;[He] 2s2 2p5;[He] 2s2 2p6;[Ne] 3s1;[Ne] 3s2;[Ne] 3s2 3p1;[Ne] 3s2 3p2;[Ne] 3s2 3p3;[Ne] 3s2 3p4;[Ne] 3s2 3p5;[Ne] 3s2 3p6;
        [Ar] 4s1;[Ar] 4s2;[Ar] 3d1 4s2;[Ar] 3d2 4s2;[Ar] 3d3 4s2;[Ar] 3d5 4s1;[Ar] 3d5 4s2;[Ar] 3d6 4s2;[Ar] 3d7 4s2;[Ar] 3d8 4s2;[Ar] 3d10 4s1;[Ar] 3d10 4s2;[Ar] 3d10 4s2 4p1;[Ar] 3d10 4s2 4p2;[Ar] 3d10 4s2 4p3;[Ar] 3d10 4s2 4p4;[Ar] 3d10 4s2 4p5;[Ar] 3d10 4s2 4p6;
        [Kr] 5s1;[Kr] 5s2;[Kr] 4d1 5s2;[Kr] 4d2 5s2;[Kr] 4d4 5s1;[Kr] 4d5 5s1;[Kr] 4d5 5s2;[Kr] 4d7 5s1;[Kr] 4d8 5s1;[Kr] 4d10;[Kr] 4d10 5s1;[Kr] 4d10 5s2;[Kr] 4d10 5s2 5p1;[Kr] 4d10 5s2 5p2;[Kr] 4d10 5s2 5p3;[Kr] 4d10 5s2 5p4;[Kr] 4d10 5s2 5p5;[Kr] 4d10 5s2 5p6;
        [Xe] 6s1;[Xe] 6s2;[Xe] 5d1 6s2;[Xe] 4f1 5d1 6s2;[Xe] 4f3 6s2;[Xe] 4f4 6s2;[Xe] 4f5 6s2;[Xe] 4f6 6s2;[Xe] 4f7 6s2;[Xe] 4f7 5d1 6s2;[Xe] 4f9 6s2;[Xe] 4f10 6s2;[Xe] 4f11 6s2;[Xe] 4f12 6s2;[Xe] 4f13 6s2;[Xe] 4f14 6s2;[Xe] 4f14 5d1 6s2;
        [Xe] 4f14 5d2 6s2;[Xe] 4f14 5d3 6s2;[Xe] 4f14 5d4 6s2;[Xe] 4f14 5d5 6s2;[Xe] 4f14 5d6 6s2;[Xe] 4f14 5d7 6s2;[Xe] 4f14 5d9 6s1;[Xe] 4f14 5d10 6s1;[Xe] 4f14 5d10 6s2;[Xe] 4f14 5d10 6s2 6p1;[Xe] 4f14 5d10 6s2 6p2;[Xe] 4f14 5d10 6s2 6p3;[Xe] 4f14 5d10 6s2 6p4;[Xe] 4f14 5d10 6s2 6p5;[Xe] 4f14 5d10 6s2 6p6;
        [Rn] 7s1;[Rn] 7s2;[Rn] 6d1 7s2;[Rn] 6d2 7s2;[Rn] 5f2 6d1 7s2;[Rn] 5f3 6d1 7s2;[Rn] 5f4 6d1 7s2;[Rn] 5f6 7s2;[Rn] 5f7 7s2;[Rn] 5f7 6d1 7s2;[Rn] 5f9 7s2;[Rn] 5f10 7s2;[Rn] 5f11 7s2;[Rn] 5f12 7s2;[Rn] 5f13 7s2;[Rn] 5f14 7s2;[Rn] 5f14 7s2 7p1;
        [Rn] 5f14 6d2 7s2;[Rn] 5f14 6d3 7s2;[Rn] 5f14 6d4 7s2;[Rn] 5f14 6d5 7s2;[Rn] 5f14 6d6 7s2;[Rn] 5f14 6d7 7s2;[Rn] 5f14 6d8 7s2;[Rn] 5f14 6d9 7s2;[Rn] 5f14 6d10 7s2;[Rn] 5f14 6d10 7s2 7p1;[Rn] 5f14 6d10 7s2 7p2;[Rn] 5f14 6d10 7s2 7p3;[Rn] 5f14 6d10 7s2 7p4;[Rn] 5f14 6d10 7s2 7p5;[Rn] 5f14 6d10 7s2 7p6
        """;

    /// <summary>The table as it is printed: a row for each period, a dot for an empty place.</summary>
    private const string Printed = """
        H . . . . . . . . . . . . . . . . He
        Li Be . . . . . . . . . . B C N O F Ne
        Na Mg . . . . . . . . . . Al Si P S Cl Ar
        K Ca Sc Ti V Cr Mn Fe Co Ni Cu Zn Ga Ge As Se Br Kr
        Rb Sr Y Zr Nb Mo Tc Ru Rh Pd Ag Cd In Sn Sb Te I Xe
        Cs Ba . Hf Ta W Re Os Ir Pt Au Hg Tl Pb Bi Po At Rn
        Fr Ra . Rf Db Sg Bh Hs Mt Ds Rg Cn Nh Fl Mc Lv Ts Og
        """;

    [Fact]
    public void The_electrons_of_all_118_elements_are_where_they_are_known_to_be()
    {
        var known = Known.Split(';').Select(k => k.Trim()).ToList();
        Assert.Equal(118, known.Count);
        Assert.Equal(118, PeriodicTable.All.Count);
        foreach (var e in PeriodicTable.All)
        {
            var electrons = PeriodicTable.Electrons(e);
            Assert.Equal(e.Number, electrons.Sum(s => s.Electrons));
            Assert.Equal((e.Symbol, known[e.Number - 1]), (e.Symbol, PeriodicTable.Written(electrons, shorter: true, n => n.ToString(CultureInfo.InvariantCulture))));
            // What the orbital boxes end with is the same, with an electron moved for each of the known exceptions.
            var (core, steps) = OrbitalsView.Work(e, 0);
            Assert.Equal(electrons.OrderBy(s => s.Name), steps[^1].After.OrderBy(s => s.Name));
            Assert.Equal(e.Number > 36, core is not null);
        }
        Assert.Equal(new[] { "Cr", "Cu", "Nb", "Mo", "Ru", "Rh", "Pd", "Ag", "La", "Ce", "Gd", "Pt", "Au", "Ac", "Th", "Pa", "U", "Np", "Cm", "Lr" },
            PeriodicTable.All.Where(e => !PeriodicTable.Filled(e.Number).SequenceEqual(PeriodicTable.Electrons(e))).Select(e => e.Symbol));
        Assert.Equal("1s² 2s² 2p⁶ 3s² 3p⁶ 3d⁶ 4s²", PeriodicTable.Written(PeriodicTable.Electrons(PeriodicTable.Of("Fe")!)));
    }

    [Fact]
    public void Every_element_stands_in_its_place_in_the_table()
    {
        var rows = Printed.Split('\n').Select(r => r.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToList();
        int placed = 0;
        for (int p = 0; p < 7; p++)
        {
            Assert.Equal(18, rows[p].Length);
            for (int g = 0; g < 18; g++)
            {
                if (rows[p][g] == ".") continue;
                var e = PeriodicTable.Of(rows[p][g])!;
                Assert.Equal((rows[p][g], g + 1, p + 1), (e.Symbol, e.Group ?? 0, e.Period));
                placed++;
            }
        }
        Assert.Equal(88, placed);
        Assert.Equal("La Ce Pr Nd Pm Sm Eu Gd Tb Dy Ho Er Tm Yb Lu", string.Join(" ", PeriodicTable.All.Where(e => e.Group is null && e.Period == 6).Select(e => e.Symbol)));
        Assert.Equal("Ac Th Pa U Np Pu Am Cm Bk Cf Es Fm Md No Lr", string.Join(" ", PeriodicTable.All.Where(e => e.Group is null && e.Period == 7).Select(e => e.Symbol)));
        // Read along the rows they are in the order of their numbers.
        Assert.Equal(PeriodicTable.All.Select(e => e.Number), PeriodicTable.All.OrderBy(e => e.Period).ThenBy(e => e.Group is <= 2 ? 0 : e.Group is null ? 1 : 2).ThenBy(e => e.Number).Select(e => e.Number));
        // Masses go up with the number, but for the pairs that are known to be the other way round.
        Assert.Equal("Ar Co Te Th U Pu Am Lv".Split(' ')[..3], PeriodicTable.All.Zip(PeriodicTable.All.Skip(1)).Where(x => x.First.Weight > x.Second.Weight && x.First.Number < 84).Select(x => x.First.Symbol));
        Assert.Equal(118, PeriodicTable.All.Select(e => e.Name).Distinct().Count());
        foreach (var (symbol, name, mass, family) in new[]
        {
            ("H", "Hydrogen", 1.008, "non-metal"), ("C", "Carbon", 12.011, "non-metal"), ("Si", "Silicon", 28.085, "metalloid"), ("Cl", "Chlorine", 35.45, "halogen"), ("K", "Potassium", 39.098, "alkali metal"),
            ("Ca", "Calcium", 40.078, "alkaline earth metal"), ("Fe", "Iron", 55.845, "transition metal"), ("Cu", "Copper", 63.546, "transition metal"), ("Zn", "Zinc", 65.38, "other metal"), ("Br", "Bromine", 79.904, "halogen"),
            ("Ag", "Silver", 107.87, "transition metal"), ("Sn", "Tin", 118.71, "other metal"), ("I", "Iodine", 126.90, "halogen"), ("Ba", "Barium", 137.33, "alkaline earth metal"), ("W", "Tungsten", 183.84, "transition metal"),
            ("Pt", "Platinum", 195.08, "transition metal"), ("Au", "Gold", 196.97, "transition metal"), ("Hg", "Mercury", 200.59, "other metal"), ("Pb", "Lead", 207.2, "other metal"), ("U", "Uranium", 238.03, "actinide"), ("Og", "Oganesson", 294, "not known"),
        })
        {
            var e = PeriodicTable.Of(symbol)!;
            Assert.Equal((name, (decimal)mass, family), (e.Name, e.Weight, e.Family));
            Assert.Same(e, PeriodicTable.Find(name.ToLowerInvariant()));
        }
        Assert.Equal(new[] { "Br", "Hg" }, PeriodicTable.All.Where(e => e.State == "liquid").Select(e => e.Symbol).OrderBy(x => x));
        Assert.Equal(11, PeriodicTable.All.Count(e => e.State == "gas"));
    }

    [Theory]
    [InlineData("H", 0, "1")]
    [InlineData("Na", 0, "2, 8, 1")]
    [InlineData("Na", 1, "2, 8")]
    [InlineData("Cl", 0, "2, 8, 7")]
    [InlineData("Cl", -1, "2, 8, 8")]
    [InlineData("O", -2, "2, 8")]
    [InlineData("K", 0, "2, 8, 8, 1")]
    [InlineData("Ca", 2, "2, 8, 8")]
    [InlineData("Fe", 0, "2, 8, 14, 2")]
    [InlineData("Fe", 2, "2, 8, 14")]
    [InlineData("Fe", 3, "2, 8, 13")]
    [InlineData("Cr", 0, "2, 8, 13, 1")]
    [InlineData("Cu", 0, "2, 8, 18, 1")]
    [InlineData("Cu", 2, "2, 8, 17")]
    [InlineData("Zn", 2, "2, 8, 18")]
    [InlineData("Sn", 2, "2, 8, 18, 18, 2")]
    [InlineData("Pb", 0, "2, 8, 18, 32, 18, 4")]
    [InlineData("U", 0, "2, 8, 18, 32, 21, 9, 2")]
    public void Shells_hold_the_electrons_of_atoms_and_ions(string symbol, int charge, string shells) =>
        Assert.Equal(shells, string.Join(", ", PeriodicTable.Shells(PeriodicTable.Of(symbol)!, charge)));

    [Fact]
    public void An_atom_is_built_electron_by_electron()
    {
        var plan = FamilyCheck.Plan(Scene("""{ "atom": "Na" }"""), false);
        int Electrons(double t) => On(plan, t).Count(f => f.Shape == "circle" && f.Text.Length == 0 && f.LastW < 30);
        Assert.Equal(4, plan.Steps.Count);
        Assert.Equal(0, Electrons(plan.Steps[0] - 0.1));
        Assert.Equal(2, Electrons(plan.Steps[1] - 0.05));
        Assert.Equal(10, Electrons(plan.Steps[2] - 0.05));
        Assert.Equal(11, Electrons(plan.Poster));
        Assert.Contains("group 1", Text(plan, plan.Poster));
        Assert.Contains("same arrangement as neon", Text(FamilyCheck.Plan(Scene("""{ "atom": "O^2-" }"""), false), 60));
        Wrong("""{ "atom": "H2O" }""", "is not one atom", "\"bond\"");
        Wrong("""{ "atom": "H^+" }""", "has no electrons left");
        Wrong("""{ "atom": "Zz" }""", "there is no element Z");
    }

    [Theory]
    [InlineData("Fe^2+", "leave 4s first", "[Ar] 3d6")]
    [InlineData("Fe^3+", "2 electrons leave 4s and 1 electron leaves 3d", "[Ar] 3d5")]
    [InlineData("Cr", "One electron moves from 4s to 3d: 3d is half full", "[Ar] 3d5 4s1")]
    [InlineData("Cu", "One electron moves from 4s to 3d: 3d is full", "[Ar] 3d10 4s1")]
    [InlineData("Pd", "2 electrons move from 5s to 4d: 4d is full", "[Kr] 4d10")]
    [InlineData("Lr", "One electron moves from 6d to 7p: the two levels lie very close", "[Rn] 5f14 7s2 7p1")]
    [InlineData("S^2-", "2 electrons come into 3p", "[Ne] 3s2 3p6")]
    [InlineData("N", "each in a box of its own", "[He] 2s2 2p3")]
    public void Orbital_boxes_say_where_electrons_go(string atom, string says, string end)
    {
        var plan = FamilyCheck.Plan(Scene($$"""{ "orbitals": "{{atom}}" }"""), false);
        Assert.Contains(says, Text(plan, plan.Poster));
        var (e, charge, _) = AtomView.Read(atom, "orbitals");
        Assert.Equal(end, PeriodicTable.Written(PeriodicTable.Electrons(e!, charge), true, n => n.ToString(CultureInfo.InvariantCulture)));
        // As many arrows are seen at the end as there are electrons outside the core.
        int core = e!.Number > 36 ? PeriodicTable.All.Last(g => g.Group == 18 && g.Number < e.Number).Number : 0;
        Assert.Equal(e.Number - charge - core, On(plan, plan.Poster + 1).Count(f => f.Data.Length > 0 && f.LastW == 15));
    }

    [Theory]
    // molecule, bonds between two atoms (pairs), lone pairs of each atom
    [InlineData("H2", "1", "0 0")]
    [InlineData("Cl2", "1", "3 3")]
    [InlineData("O2", "2", "2 2")]
    [InlineData("N2", "3", "1 1")]
    [InlineData("HCl", "1", "0 3")]
    [InlineData("CO", "3", "1 1")]
    [InlineData("H2O", "1 1", "2 0 0")]
    [InlineData("NH3", "1 1 1", "1 0 0 0")]
    [InlineData("CH4", "1 1 1 1", "0 0 0 0 0")]
    [InlineData("CO2", "2 2", "0 2 2")]
    [InlineData("HCN", "1 3", "0 0 1")]
    [InlineData("C2H4", "2 1 1 1 1", "0 0 0 0 0 0")]
    [InlineData("C2H2", "3 1 1", "0 0 0 0")]
    [InlineData("C2H6", "1 1 1 1 1 1 1", "0 0 0 0 0 0 0 0")]
    [InlineData("H2O2", "1 1 1", "2 2 0 0")]
    [InlineData("BF3", "1 1 1", "0 3 3 3")]
    [InlineData("SO2", "2 2", "1 2 2")]
    [InlineData("SF6", "1 1 1 1 1 1", "0 3 3 3 3 3 3")]
    [InlineData("PCl3", "1 1 1", "1 3 3 3")]
    [InlineData("NH4^+", "1 1 1 1", "0 0 0 0 0")]
    [InlineData("OH^-", "1", "3 0")]
    [InlineData("H3O^+", "1 1 1", "1 0 0 0")]
    public void Molecules_share_the_electrons_they_should(string text, string pairs, string lone)
    {
        var (ions, m, wrong) = BondView.Work(text);
        Assert.Null(wrong);
        Assert.Null(ions);
        Assert.Equal(pairs, string.Join(" ", m!.Bonds.Select(b => b.Order)));
        if (text is not ("HCl" or "HCN")) Assert.Equal(lone, string.Join(" ", m.Lone));
        // No electron is lost or made.
        int all = m.Atoms.Sum(PeriodicTable.Outer) - m.Charge;
        Assert.Equal(all, m.Bonds.Sum(b => b.Order) * 2 + m.Lone.Sum() * 2);
        var plan = FamilyCheck.Plan(Scene($$"""{ "bond": "{{text}}" }"""), false);
        Assert.Equal(all, On(plan, plan.Poster + 1).Count(f => f.Layer == 3) - m.Atoms.Distinct().Count() - (m.Atoms.Distinct().Count() == 1 ? 1 : 0) - (m.Extra > 0 ? 1 : 0));
    }

    [Theory]
    [InlineData("NaCl", 1, 1)]
    [InlineData("MgO", 2, 2)]
    [InlineData("MgCl2", 2, 1)]
    [InlineData("Na2O", 1, 2)]
    [InlineData("Al2O3", 3, 2)]
    [InlineData("AlF3", 3, 1)]
    [InlineData("Li3N", 1, 3)]
    [InlineData("KH", 1, 1)]
    [InlineData("CaS", 2, 2)]
    public void Salts_give_and_take_whole_electrons(string text, int gives, int takes)
    {
        var (ions, _, wrong) = BondView.Work(text);
        Assert.Null(wrong);
        Assert.Equal((gives, takes), (ions!.Gives, ions.Takes));
        Assert.Equal(ions.Metals * gives, ions.Others * takes);
    }

    [Theory]
    [InlineData("MgCl", "the salt is MgCl2, not MgCl")]
    [InlineData("NaO", "the salt is Na2O")]
    [InlineData("AlO", "the salt is Al2O3")]
    [InlineData("FeCl3", "iron can give different numbers of electrons")]
    [InlineData("NO", "do not pair up")]
    [InlineData("NO2", "do not pair up")]
    [InlineData("H2SO4", "do not pair up")]
    [InlineData("He2", "has a full outer shell")]
    [InlineData("NaOH", "with two elements")]
    [InlineData("C", "is one atom")]
    public void What_does_not_bond_simply_is_told(string text, string says) => Wrong($$"""{ "bond": "{{text}}" }""", says);

    [Theory]
    [InlineData("group 17", "F Cl Br I At Ts", "Group 17")]
    [InlineData("Group 1", "H Li Na K Rb Cs Fr", "Group 1")]
    [InlineData("period 2", "Li Be B C N O F Ne", "Period 2")]
    [InlineData("noble gases", "He Ne Ar Kr Xe Rn", "Noble gases")]
    [InlineData("halogen", "F Cl Br I At", "Halogens")]
    [InlineData("alkali metals", "Li Na K Rb Cs Fr", "Alkali metals")]
    [InlineData("metalloids", "B Si Ge As Sb Te", "Metalloids")]
    [InlineData("liquids", "Br Hg", "Liquids")]
    [InlineData("gases", "H He N O F Ne Cl Ar Kr Xe Rn", "Gases")]
    [InlineData("Na K Rb", "Na K Rb", "Sodium, Potassium and Rubidium")]
    [InlineData("iron, cobalt", "Fe Co", "Iron and Cobalt")]
    public void A_part_of_the_table_is_found_by_its_name(string light, string symbols, string title)
    {
        var lit = TableView.Lit(light);
        Assert.Null(lit.Problem);
        Assert.Equal(symbols, string.Join(" ", lit.Elements.Select(e => e.Symbol)));
        Assert.Equal(title, lit.Title);
    }

    [Fact]
    public void The_table_lights_and_opens_what_its_steps_say()
    {
        var plan = FamilyCheck.Plan(Scene("""{ "table": true, "steps": [{ "light": "group 17" }, { "open": 26 }, { "light": "d block" }] }"""), false);
        string At(double t) => Text(plan, t);
        Assert.Contains("7 outer electrons", At(plan.Steps[1] - 0.1));
        Assert.Contains("Group 8, period 4, transition metal", At(plan.Steps[2] - 0.1));
        Assert.Contains("[Ar] 3d^6^ 4s^2^", At(plan.Steps[2] - 0.1));
        Assert.Contains("55.845", At(plan.Steps[2] - 0.1));
        double t = plan.Steps[1] - 0.1;
        Assert.Equal(118, PeriodicTable.All.Count(e => plan.Sheet.Figures.Any(f => f.At(t).Text.To == e.Symbol && f.At(t).Opacity > 0.35)));
        Wrong("""{ "table": true, "steps": [{ "light": "group 19" }] }""", "groups go from 1 to 18");
        Wrong("""{ "table": true, "steps": [{ "light": "Na Kk" }] }""", "\\\"Kk\\\" is not an element".Replace("\\\"", "\""));
        Wrong("""{ "table": true, "steps": [{ "open": "Kk" }] }""", "is not an element");
        Wrong("""{ "table": true, "steps": [{}] }""", "needs \"light\"");
    }

    // ------------------------------------------------------------------------------------------------ amounts and energy

    [Theory]
    // given | equation | asked for | the answer, worked out by hand | lines
    [InlineData("10 g NaOH", null, "mol NaOH", "0.25 mol", 2)]
    [InlineData("2.4 g Mg", "2Mg + O2 -> 2MgO", "g MgO", "4.0 g", 5)]
    [InlineData("2.4 g Mg", "2Mg + O2 -> 2MgO", "mass of MgO", "4.0 g", 5)]
    [InlineData("25.0 cm3 HCl|0.100 mol/dm3 HCl|20.0 cm3 NaOH", "HCl + NaOH -> NaCl + H2O", "mol/dm3 NaOH", "0.125 mol/dm^3^", 5)]
    [InlineData("25.0 cm3 H2SO4|0.0500 mol/dm3 H2SO4|20.0 cm3 NaOH", "H2SO4 + 2NaOH -> Na2SO4 + 2H2O", "concentration of NaOH", "0.125 mol/dm^3^", 5)]
    [InlineData("5.0 g CaCO3", "CaCO3 + 2HCl -> CaCl2 + H2O + CO2", "dm3 CO2", "1.2 dm^3^", 4)]
    [InlineData("5.0 g CaCO3", "CaCO3 + 2HCl -> CaCl2 + H2O + CO2", "cm3 CO2", "1200 cm^3^", 5)]
    [InlineData("0.500 mol O2", null, "dm3 O2", "12.0 dm^3^", 1)]
    [InlineData("1.2 dm3 CO2", null, "mol CO2", "0.050 mol", 1)]
    [InlineData("18 g H2O", null, "particles H2O", "6.0 × 10^23^ particles", 3)]
    [InlineData("2.4 g Mg|1.0 g O2", "2Mg + O2 -> 2MgO", "g MgO", "2.5 g", 8)]
    [InlineData("250 cm3 NaOH|0.100 mol/dm3 NaOH", null, "g NaOH", "1.00 g", 4)]
    [InlineData("10.0 g NaOH|250 cm3 NaOH", null, "mol/dm3 NaOH", "1.00 mol/dm^3^", 4)]
    [InlineData("5.85 g NaCl|500 mL NaCl", null, "mol/L NaCl", "0.200 mol/L", 4)]
    [InlineData("4.0 g NaOH|0.50 dm3 NaOH", null, "g/dm3 NaOH", "8.0 g/dm^3^", 1)]
    [InlineData("8.0 g/dm3 NaOH", null, "mol/dm3 NaOH", "0.20 mol/dm^3^", 2)]
    [InlineData("0.100 mol/dm3 NaCl", null, "g/dm3 NaCl", "5.84 g/dm^3^", 2)]
    [InlineData("8.0 g/dm3 NaOH|250 cm3 NaOH", null, "g NaOH", "2.0 g", 2)]
    [InlineData("2.0 g NaOH|8.0 g/dm3 NaOH", null, "cm3 NaOH", "250 cm^3^", 2)]
    [InlineData("3.0x10^23 atoms C", null, "g C", "6.0 g", 3)]
    [InlineData("0.0250 mol NaOH|0.100 mol dm^-3 NaOH", null, "cm3 NaOH", "250 cm^3^", 2)]
    [InlineData("1.0 kg Fe2O3", "Fe2O3 + 3CO -> 2Fe + 3CO2", "g Fe", "700 g", 6)]
    public void Amounts_are_worked_out_with_their_units(string given, string? equation, string find, string answer, int lines)
    {
        var (made, wrong) = AmountsView.Solve(new ChemistryAmounts { Given = given.Split('|').ToList(), Equation = equation, Find = find }, null);
        Assert.Null(wrong);
        Assert.Equal(answer, made!.Answer);
        Assert.Equal(answer, made.Lines[^1].Result);
        Assert.Equal(lines, made.Lines.Count);
    }

    [Fact]
    public void The_working_carries_its_numbers_and_units_from_line_to_line()
    {
        var made = AmountsView.Solve(new ChemistryAmounts { Given = new() { "2.4 g Mg" }, Equation = "2Mg + O2 -> 2MgO", Find = "g MgO" }, null).Made!;
        Assert.Equal(new[]
        {
            "Molar mass of Mg||from the periodic table: magnesium|24.305 g/mol",
            "Moles of Mg|n = m ÷ M|2.4 g ÷ 24.305 g/mol|0.0987 mol",
            "Moles of MgO|2 Mg : 2 MgO|0.0987 mol × 2 ÷ 2|0.0987 mol",
            "Molar mass of MgO||24.305 + 15.999|40.30 g/mol",
            "Mass of MgO|m = n × M|0.0987 mol × 40.30 g/mol|4.0 g",
        }, made.Lines.Select(l => $"{l.Title}|{l.Rule}|{l.Numbers}|{l.Result}"));
        made = AmountsView.Solve(new ChemistryAmounts { Given = new() { "2.4 g Mg", "1.0 g O2" }, Equation = "2Mg + O2 -> 2MgO", Find = "g MgO" }, 1).Made!;
        Assert.Contains(made.Lines, l => l.Result == "O~2~ runs out" && l.Numbers.Contains("O~2~: 0.0313 ÷ 1 = 0.0313"));
        Assert.Contains(made.Lines, l => l.Numbers == "24.3 + 16.0" && l.Result == "40.3 g/mol");
        Assert.Equal("249.68 g/mol", AmountsView.Solve(new ChemistryAmounts { Find = "g/mol CuSO4.5H2O" }, null).Made!.Answer);
        Assert.Equal("11 dm^3^", AmountsView.Solve(new ChemistryAmounts { Given = new() { "0.50 mol O2" }, Find = "dm3 O2", GasVolume = 22.4m }, null).Made!.Answer);
        Assert.Equal("0.2500 mol", AmountsView.Solve(new ChemistryAmounts { Given = new() { "10 g NaOH" }, Find = "mol NaOH", Figures = 4 }, null).Made!.Answer);
    }

    [Theory]
    [InlineData(0.0987449, 3, "0.0987")]
    [InlineData(3.9796, 2, "4.0")]
    [InlineData(0.99889, 3, "0.999")]
    [InlineData(0.99999, 3, "1.00")]
    [InlineData(1234.5, 2, "1200")]
    [InlineData(0.00002345, 3, "2.35 × 10^−5^")]
    [InlineData(1500000, 2, "1.5 × 10^6^")]
    [InlineData(0.05, 2, "0.050")]
    public void Numbers_keep_the_figures_that_count(double value, int figures, string shown) => Assert.Equal(shown, AmountsView.Sig((decimal)value, figures));

    [Fact]
    public void Amounts_that_cannot_be_worked_out_say_what_is_missing()
    {
        Wrong("""{ "amounts": { "given": ["2.4 Mg"], "find": "g MgO" } }""", "is not a number, a unit and a substance");
        Wrong("""{ "amounts": { "given": ["2.4 g Mg"], "find": "g MgO" } }""", "give the reaction between them in \"equation\"");
        Wrong("""{ "amounts": { "given": ["2.4 g Mg"], "find": "g MgO", "equation": "Mg + O2 -> MgO" } }""", "does not balance", "2Mg + O2 -> 2MgO");
        Wrong("""{ "amounts": { "given": ["2.4 g Fe"], "find": "g MgO", "equation": "2Mg + O2 -> 2MgO" } }""", "Fe is not in the equation");
        Wrong("""{ "amounts": { "given": ["25 cm3 HCl", "0.1 mol/dm3 HCl"], "find": "mol/dm3 NaOH", "equation": "HCl + NaOH -> NaCl + H2O" } }""", "needs the volume of its solution");
        Wrong("""{ "amounts": { "given": ["2 stone Mg"], "find": "mol Mg" } }""", "the unit \"stone\" is not known");
        Wrong("""{ "amounts": { "given": [], "find": "mol Mg" } }""", "say what is known");
        Wrong("""{ "amounts": { "given": ["2 g Mg"], "find": "" } }""", "say what to work out");
        Wrong("""{ "amounts": { "given": ["2 g Mg"], "find": "g Mg" } }""", "is known already");
        Wrong("""{ "amounts": { "given": ["2 mol Mg"], "find": "mol Mg" } }""", "known in moles already");
        Wrong("""{ "amounts": { "given": ["2 mol e^-"], "find": "g e^-" } }""", "not for electrons");
        Wrong("""{ "amounts": { "given": ["3.0x10^23 dm3 CO2"], "find": "particles CO2" } }""", "too large or too small to work with");
    }

    [Fact]
    public void An_ion_that_is_not_made_in_chemistry_is_told()
    {
        Wrong("""{ "atom": "Na^2+" }""", "sodium has 1 electron outside a full noble gas and loses no more than that one: Na^+");
        Wrong("""{ "orbitals": "Sr^8+" }""", "strontium has 2 electrons outside a full noble gas", "Sr^2+");
        Wrong("""{ "orbitals": "O^3-" }""", "oxygen takes in 2 electrons at most: O^2-");
        Wrong("""{ "atom": "Fe^2-" }""", "iron is a metal: it loses electrons, so the charge of its ion is above 0");
        Wrong("""{ "atom": "Ne^-" }""", "neon forms no ion with a charge below 0");
        Wrong("""{ "structure": "C." }""", "a dot stands between two molecules");
    }

    [Fact]
    public void The_energy_curve_is_drawn_to_scale_and_checked()
    {
        var (k, wrong) = EnergyView.Work(new ChemistryEnergy { Reactants = "N2 + 3H2", Products = "2NH3", Change = "-92 kJ/mol", Activation = "335", Catalyst = "150", With = "Fe" });
        Assert.Empty(wrong);
        Assert.True(k!.GivesOut && k.Catalysed);
        Assert.Equal((-92, 335, 150), (k.DrawnChange, k.DrawnPeak, k.DrawnLower));
        Assert.False(EnergyView.Work(new ChemistryEnergy { Change = "+178", Activation = "250" }).Made!.GivesOut);
        Wrong("""{ "energy": { "change": 178, "activation": 100 } }""", "more than the energy taken in (178)");
        Wrong("""{ "energy": { "change": -92, "activation": 335, "catalyst": 400 } }""", "a catalyst lowers the activation energy");
        Wrong("""{ "energy": { "change": "big" } }""", "write the energy change with its sign");
        Wrong("""{ "energy": { "reactants": "N2 + H2", "products": "2NH3", "change": -92 } }""", "does not balance", "N2 + 3H2 -> 2NH3");
        Wrong("""{ "energy": { "change": "-92 kJ/mol", "activation": "80 kcal/mol" } }""", "different units");
    }

    [Theory]
    [InlineData("Na", 1, "[He] 2s2 2p6")]
    [InlineData("Mg", 2, "[He] 2s2 2p6")]
    [InlineData("O", -2, "[He] 2s2 2p6")]
    [InlineData("N", -3, "[He] 2s2 2p6")]
    [InlineData("Cl", -1, "[Ne] 3s2 3p6")]
    [InlineData("H", -1, "1s2")]
    [InlineData("Ti", 4, "[Ne] 3s2 3p6")]
    [InlineData("Cr", 3, "[Ar] 3d3")]
    [InlineData("Mn", 2, "[Ar] 3d5")]
    [InlineData("Fe", 2, "[Ar] 3d6")]
    [InlineData("Fe", 3, "[Ar] 3d5")]
    [InlineData("Cu", 1, "[Ar] 3d10")]
    [InlineData("Cu", 2, "[Ar] 3d9")]
    [InlineData("Zn", 2, "[Ar] 3d10")]
    [InlineData("Ag", 1, "[Kr] 4d10")]
    [InlineData("Sn", 2, "[Kr] 4d10 5s2")]
    [InlineData("Sn", 4, "[Kr] 4d10")]
    [InlineData("La", 3, "[Kr] 4d10 5s2 5p6")]
    [InlineData("Ce", 3, "[Xe] 4f1")]
    [InlineData("Ce", 4, "[Kr] 4d10 5s2 5p6")]
    [InlineData("Eu", 2, "[Xe] 4f7")]
    [InlineData("Eu", 3, "[Xe] 4f6")]
    [InlineData("Gd", 3, "[Xe] 4f7")]
    [InlineData("Lu", 3, "[Xe] 4f14")]
    [InlineData("Pt", 2, "[Xe] 4f14 5d8")]
    [InlineData("Au", 3, "[Xe] 4f14 5d8")]
    [InlineData("Hg", 2, "[Xe] 4f14 5d10")]
    [InlineData("Pb", 2, "[Xe] 4f14 5d10 6s2")]
    [InlineData("Pb", 4, "[Xe] 4f14 5d10")]
    [InlineData("U", 4, "[Rn] 5f2")]
    [InlineData("Pu", 3, "[Rn] 5f5")]
    public async Task Ions_lose_and_take_the_right_electrons(string symbol, int charge, string left)
    {
        var e = PeriodicTable.Of(symbol)!;
        Assert.Equal(left, PeriodicTable.Written(PeriodicTable.Electrons(e, charge), true, n => n.ToString(CultureInfo.InvariantCulture)));
        Assert.Equal(e.Number - charge, PeriodicTable.Shells(e, charge).Sum());
        string ion = $"{symbol}^{(Math.Abs(charge) == 1 ? "" : Math.Abs(charge).ToString(CultureInfo.InvariantCulture))}{(charge > 0 ? "+" : "-")}";
        await FamilyCheck.AllAsync(new[] { Scene($$"""{ "orbitals": "{{ion}}" }"""), Scene($$"""{ "atom": "{{ion}}" }""") }, uprightToo: true);
    }

    [Theory]
    [InlineData("Cl", -1, "chloride ion")]
    [InlineData("O", -2, "oxide ion")]
    [InlineData("S", -2, "sulfide ion")]
    [InlineData("Na", 1, "sodium ion")]
    [InlineData("Mg", 2, "magnesium ion")]
    [InlineData("Al", 3, "aluminium ion")]
    [InlineData("Zn", 2, "zinc ion")]
    [InlineData("Ag", 1, "silver ion")]
    [InlineData("Fe", 2, "iron(II) ion")]
    [InlineData("Fe", 3, "iron(III) ion")]
    [InlineData("Cu", 1, "copper(I) ion")]
    [InlineData("Pb", 2, "lead(II) ion")]
    [InlineData("Hg", 2, "mercury(II) ion")]
    [InlineData("Sn", 4, "tin(IV) ion")]
    [InlineData("Te", -2, "telluride ion")]
    [InlineData("P", -3, "phosphide ion")]
    [InlineData("H", 1, "hydrogen ion")]
    [InlineData("H", -1, "hydride ion")]
    public void Ions_have_their_right_names(string symbol, int charge, string name) => Assert.Equal(name, PeriodicTable.IonName(PeriodicTable.Of(symbol)!, charge));

    // ------------------------------------------------------------------------------------------------ structures

    [Theory]
    [InlineData("water", "H2O")]
    [InlineData("ammonia", "NH3")]
    [InlineData("[OH-]", "OH^-")]
    [InlineData("[H][O+]([H])[H]", "H3O^+")]
    [InlineData("O[N+](=O)[O-]", "HNO3")]
    [InlineData("OP(=O)(O)O", "H3PO4")]
    [InlineData("OC(=O)[O-]", "HCO3^-")]
    [InlineData("[O-]C(=O)[O-]", "CO3^2-")]
    [InlineData("methane", "CH4")]
    [InlineData("ethanol", "C2H6O")]
    [InlineData("ethene", "C2H4")]
    [InlineData("ethyne", "C2H2")]
    [InlineData("carbon dioxide", "CO2")]
    [InlineData("hydrogen cyanide", "HCN")]
    [InlineData("ethanoic acid", "C2H4O2")]
    [InlineData("ethyl ethanoate", "C4H8O2")]
    [InlineData("glycine", "C2H5NO2")]
    [InlineData("alanine", "C3H7NO2")]
    [InlineData("glycerol", "C3H8O3")]
    [InlineData("urea", "CH4N2O")]
    [InlineData("cyclohexane", "C6H12")]
    [InlineData("cyclohexene", "C6H10")]
    [InlineData("benzene", "C6H6")]
    [InlineData("toluene", "C7H8")]
    [InlineData("phenol", "C6H6O")]
    [InlineData("phenylamine", "C6H7N")]
    [InlineData("benzoic acid", "C7H6O2")]
    [InlineData("nitrobenzene", "C6H5NO2")]
    [InlineData("naphthalene", "C10H8")]
    [InlineData("pyridine", "C5H5N")]
    [InlineData("acetylsalicylic acid", "C9H8O4")]
    [InlineData("caffeine", "C8H10N4O2")]
    [InlineData("glucose", "C6H12O6")]
    [InlineData("c1cc[nH]c1", "C4H5N")]
    [InlineData("c1ccoc1", "C4H4O")]
    [InlineData("OS(=O)(=O)O", "H2SO4")]
    [InlineData("[NH4+]", "NH4^+")]
    [InlineData("[O-]C(=O)C", "C2H3O2^-")]
    [InlineData("C[N+](C)(C)C", "C4H12N^+")]
    [InlineData("[H][H]", "H2")]
    [InlineData("c1ccc2cc3ccccc3cc2c1", "C14H10")]
    public void Structures_have_the_right_atoms(string text, string formula)
    {
        var g = MolGraph.Parse(text);
        Assert.Equal(formula, g.Formula());
        Assert.Equal(formula, g.WithHydrogens().Formula());
        // Every carbon has its four bonds, a charged one three.
        for (int i = 0; i < g.Atoms.Count; i++) if (g.Atoms[i].Symbol == "C") Assert.Equal(4 - Math.Abs(g.Atoms[i].Charge), g.BondsOf(i));
    }

    [Fact]
    public void Every_named_structure_is_laid_out_with_nothing_on_anything_else()
    {
        foreach (var (name, line) in MolGraph.Names)
            foreach (bool all in new[] { false, true })
            {
                var g = all ? MolGraph.Parse(line).WithHydrogens() : MolGraph.Parse(line);
                MolLayout.Place(g, all);
                Apart(g, name, all);
            }
    }

    private static void Apart(MolGraph g, string name, bool all)
    {
        double Far(int i, int j) => Math.Sqrt(Math.Pow(g.Atoms[i].X - g.Atoms[j].X, 2) + Math.Pow(g.Atoms[i].Y - g.Atoms[j].Y, 2));
        foreach (var b in g.Bonds) Assert.True(Far(b.A, b.B) is > 0.99 and < 2.51, $"{name}: the bond {g.Atoms[b.A].Id}-{g.Atoms[b.B].Id} is {Far(b.A, b.B):0.00} long");
        for (int i = 0; i < g.Atoms.Count; i++)
            for (int j = i + 1; j < g.Atoms.Count; j++)
                if (g.Atoms[i].Part == g.Atoms[j].Part) Assert.True(Far(i, j) > 0.6, $"{name}{(all ? " with all atoms" : "")}: {g.Atoms[i].Id} and {g.Atoms[j].Id} stand {Far(i, j):0.00} apart");
        for (int a = 0; a < g.Bonds.Count; a++)
            for (int b = a + 1; b < g.Bonds.Count; b++)
            {
                var (p, q) = (g.Bonds[a], g.Bonds[b]);
                if (p.Has(q.A) || p.Has(q.B)) continue;
                Assert.False(MolLayout.Cross(g.Atoms[p.A].X, g.Atoms[p.A].Y, g.Atoms[p.B].X, g.Atoms[p.B].Y, g.Atoms[q.A].X, g.Atoms[q.A].Y, g.Atoms[q.B].X, g.Atoms[q.B].Y), $"{name}: two bonds cross");
            }
    }

    [Theory]
    [InlineData("benzene", 1, 6)]
    [InlineData("naphthalene", 2, 6)]
    [InlineData("caffeine", 2, 5)]
    [InlineData("C1CC1", 1, 3)]
    [InlineData("C1CCC1", 1, 4)]
    [InlineData("C1CCC2(CC1)CCCC2", 2, 5)]
    [InlineData("C1CCCCCCC1", 1, 8)]
    [InlineData("CCO", 0, 0)]
    public void Rings_are_drawn_as_regular_rings(string text, int rings, int smallest)
    {
        var g = MolGraph.Parse(text);
        var found = g.Rings();
        Assert.Equal(rings, found.Count);
        if (rings == 0) return;
        Assert.Equal(smallest, found.Min(r => r.Count));
        MolLayout.Place(g, false);
        foreach (var ring in found)
        {
            double cx = ring.Average(i => g.Atoms[i].X), cy = ring.Average(i => g.Atoms[i].Y), r = 0.5 / Math.Sin(Math.PI / ring.Count);
            foreach (int i in ring) Assert.Equal(r, Math.Sqrt(Math.Pow(g.Atoms[i].X - cx, 2) + Math.Pow(g.Atoms[i].Y - cy, 2)), 3);
        }
    }

    [Fact]
    public void A_benzene_ring_has_a_double_bond_at_every_second_side()
    {
        var g = MolGraph.Parse("benzene");
        var ring = g.Rings()[0];
        var orders = Enumerable.Range(0, 6).Select(k => g.Between(ring[k], ring[(k + 1) % 6])!.Order).ToList();
        Assert.Equal(3, orders.Count(o => o == 2));
        Assert.All(Enumerable.Range(0, 6), k => Assert.NotEqual(orders[k], orders[(k + 1) % 6]));
    }

    [Theory]
    [InlineData("ethanol", "hydroxyl,methyl")]
    [InlineData("ethanoic acid", "carboxyl,methyl")]
    [InlineData("ethyl ethanoate", "ester,methyl")]
    [InlineData("ethanamide", "amide,methyl")]
    [InlineData("propanone", "ketone,methyl")]
    [InlineData("ethanal", "aldehyde,methyl")]
    [InlineData("ethylamine", "amine,methyl")]
    [InlineData("ethoxyethane", "ether,methyl")]
    [InlineData("glycine", "carboxyl,amine")]
    [InlineData("acetylsalicylic acid", "benzene ring,carboxyl,ester,methyl")]
    [InlineData("nitrobenzene", "benzene ring,nitro")]
    [InlineData("ethanenitrile", "nitrile,methyl")]
    [InlineData("propene", "alkene,methyl")]
    [InlineData("ethyne", "alkyne")]
    [InlineData("phenol", "benzene ring,hydroxyl")]
    [InlineData("trichloromethane", "halogen")]
    [InlineData("urea", "amide")]
    [InlineData("cyclohexene", "alkene")]
    [InlineData("CCS", "thiol,methyl")]
    [InlineData("hexane", "methyl")]
    [InlineData("water", "")]
    public void The_groups_of_a_molecule_are_found(string text, string groups)
    {
        Assert.Equal(groups, string.Join(",", MolGraph.Parse(text).Found().Select(f => f.Name).Distinct()));
        Assert.Equal(groups, string.Join(",", MolGraph.Parse(text).WithHydrogens().Found().Select(f => f.Name).Distinct()));
    }

    [Theory]
    [InlineData("CH3CH2OH", "hydrogens are added by themselves")]
    [InlineData("C(C)(C)(C)(C)C", "C1 has 5 bonds: carbon makes 4")]
    [InlineData("CO(C)C", "O1 has 3 bonds: oxygen makes 2")]
    [InlineData("CN(C)(C)C", "with four it has a charge: [N+]")]
    [InlineData("C1CC", "that is not closed")]
    [InlineData("CC(C", "a branch is not closed")]
    [InlineData("CC)C", "closed that was not opened")]
    [InlineData("C2H6", "opens a ring that is not closed")]
    [InlineData("NaCl", "sodium is written in square brackets")]
    [InlineData("Xx", "does not belong in a molecule on one line")]
    [InlineData("[Q]", "is not an atom")]
    [InlineData("C==C", "two bonds stand together")]
    [InlineData("CC=", "a bond stands at the end")]
    [InlineData("c1cccc1", "small letters do not make an aromatic ring")]
    [InlineData("[CH5]", "C1 has 5 bonds")]
    [InlineData("[NH4]", "N1 has 4 bonds")]
    [InlineData("propanol", "is not a name that is known here")]
    [InlineData("", "the structure is empty")]
    public void A_wrong_structure_says_what_to_write(string text, string says) => Assert.Contains(says, MolGraph.Problem(text) ?? "nothing wrong", StringComparison.Ordinal);

    // ------------------------------------------------------------------------------------------------ mechanisms

    [Theory]
    // molecules | arrows of each step | what comes of it
    [InlineData("[OH-].CBr", "O1 -> C1, C1-Br1 -> Br1", "CH4O + Br^-")]
    [InlineData("C=C.[H]Br", "C1-C2 -> C2-H1, H1-Br1 -> Br1|Br1 -> C1", "C2H5^+ + Br^-|C2H5Br")]
    [InlineData("CC(C)(C)Br.O", "C2-Br1 -> Br1|O1 -> C2", "C4H9^+ + Br^- + H2O|C4H11O^+ + Br^-")]
    [InlineData("[C-]#N.CC=O", "C1 -> C3, C3-O1 -> O1", "C3H4NO^-")]
    [InlineData("[OH-].[H]CC(Br)C", "O1 -> H1, H1-C1 -> C1-C2, C2-Br1 -> Br1", "H2O + C3H6 + Br^-")]
    [InlineData("O.[H]Cl", "O1 -> H1, H1-Cl1 -> Cl1", "H3O^+ + Cl^-")]
    [InlineData("N.[H]Cl", "N1 -> H1, H1-Cl1 -> Cl1", "NH4^+ + Cl^-")]
    [InlineData("c1ccccc1.O=[N+]=O", "C1-C2 -> C1-N1, N1-O1 -> O1", "C6H6NO2^+")]
    [InlineData("CC(=O)[O-]", "O2 -> O2-C2, C2-O1 -> O1", "C2H3O2^-")]
    public void Arrows_move_the_electrons_and_the_charges_follow(string start, string arrows, string gives)
    {
        var g = MolGraph.Parse(start);
        int charge = g.Atoms.Sum(a => a.Charge);
        string atoms = string.Join(" ", g.Atoms.Select(a => a.Id));
        var steps = new List<string>();
        foreach (var step in arrows.Split('|'))
        {
            g = g.After(step.Split(',').Select(a => g.Arrow(a.Trim())).ToList());
            steps.Add(string.Join(" + ", g.Atoms.Select(a => a.Part).Distinct().Select(p => g.Formula(p))));
            Assert.Equal(charge, g.Atoms.Sum(a => a.Charge));
            Assert.Equal(atoms, string.Join(" ", g.Atoms.Select(a => a.Id)));
        }
        Assert.Equal(gives, string.Join("|", steps));
    }

    [Fact]
    public void A_mechanism_with_wrong_arrows_says_so()
    {
        string With(string arrows, string start = "[OH-].CBr") => $$"""{ "structure": "{{start}}", "steps": [{ "arrows": [{{string.Join(", ", arrows.Split(',').Select(a => $"\"{a.Trim()}\""))}}] }] }""";
        Wrong(With("O1 -> C1"), "after these arrows C1 has 5 bonds", "Move the electrons of one of its bonds away");
        Wrong(With("C1 -> O1"), "C1 has no lone pair to give");
        Wrong(With("O1 -> C9"), "there is no atom C9; it has O1, C1, Br1");
        Wrong(With("O1-C1 -> O1"), "O1 and C1 have no bond between them");
        Wrong(With("C1-Br1 -> O1"), "the electrons of a bond go to one of its two atoms");
        Wrong(With("O1"), "an arrow is written with where the electrons are and where they go");
        Wrong(With("O1 -> H1"), "A hydrogen that an arrow needs is written as an atom of its own");
        Wrong("""{ "structure": "[OH-].CBr", "steps": [{ "arrows": ["O1 -> C1", "C1-Br1 -> Br1"] }, { "note": "Done" }] }""", "step 2 of the mechanism has no \"arrows\"");
        Wrong("""{ "structure": "ethanol", "groups": ["carboxyl"] }""", "the molecule has no carboxyl group: it has hydroxyl, methyl");
        Wrong("""{ "structure": "ethanol", "groups": ["glue"] }""", "\"glue\" is not a group that is known");
        Wrong("""{ "structure": "ethanol", "steps": [{ "light": "C7" }] }""", "there is no atom C7");
        Wrong("""{ "structure": "ethanol", "style": "fancy" }""", "\"style\" is \"skeleton\" or \"atoms\"");
        Wrong("""{ "structure": "C1CC2CCC1C2" }""", "share more than one bond");
        Wrong("""{ "structure": "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC" }""", "too large to be read");
    }

    [Fact]
    public Task Every_named_molecule_is_whole_and_calm() => FamilyCheck.AllAsync(MolGraph.Names.Keys.Select((name, k) =>
        Scene($$"""{ "structure": "{{name}}", "style": "{{(k % 2 == 0 ? "skeleton" : "atoms")}}"{{(MolGraph.Parse(name).Found().Any(f => f.Name != "methyl") ? ", \"groups\": [\"all\"]" : "")}} }""")).ToList(), uprightToo: true);

    // ------------------------------------------------------------------------------------------------ the lab

    [Theory]
    [InlineData("""{ "structure": "carboxyl" }""", "The carboxyl group, with R for the rest of the molecule, drawn with its atoms and bonds.")]
    [InlineData("""{ "structure": "[Na+].[Cl-]" }""", "The structure of Na⁺ and Cl⁻, drawn with its atoms and bonds.")]
    [InlineData("""{ "structure": "phenol", "groups": ["hydroxyl"] }""", "The structure of phenol, C₆H₆O, drawn as lines with carbon at the corners; lit and named: hydroxyl.")]
    [InlineData("""{ "structure": "[OH-].CBr", "steps": [{ "arrows": ["O1 -> C1", "C1-Br1 -> Br1"] }] }""", "A mechanism from OH⁻ and CH₃Br to CH₄O and Br⁻, with curly arrows for the electrons. A lone pair of O makes a bond with C; the C–Br electrons go to Br.")]
    [InlineData("""{ "amounts": { "find": "g/mol CuSO4.5H2O" } }""", "The molar mass of CuSO₄·5H₂O is worked out line by line: Molar mass of CuSO₄·5H₂O: 249.68 g/mol.")]
    [InlineData("""{ "lab": "beaker, burner" }""", "Pieces of a laboratory side by side. Beaker: holds and mixes liquids; its marks are rough. Burner: heats with a gas flame.")]
    [InlineData("""{ "lab": "titration", "contents": { "burette": "HCl(aq)" } }""", "A set-up for titration, piece by piece: conical flask (alkali with an indicator), white tile, stand and clamp, burette (HCl(aq)), tap. At the end point the indicator changes colour: close the tap and read the burette again.")]
    public void Each_picture_is_told_for_viewers_who_cannot_see_it(string part, string told) =>
        Assert.Equal(told, new ChemistryFamily().Describe(new Scene { Kind = SceneKind.Chemistry, Chemistry = System.Text.Json.JsonSerializer.Deserialize<ClickTrail.Core.Video.Chemistry>(part, new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true }) }));

    [Fact]
    public void A_wrong_set_up_says_what_there_is()
    {
        Wrong("""{ "lab": "destilation" }""", "\"destilation\" is not known", "distillation, reflux, titration");
        Wrong("""{ "lab": "beaker, bucket" }""", "\"bucket\" is not known");
        Wrong("""{ "lab": "titration", "contents": { "flask": "NaOH(aq)" } }""", "\"flask\" is not a piece of this set-up: conical flask, white tile");
        Wrong("""{ "lab": "beaker", "contents": { "beaker": "water" } }""", "\"contents\" belongs to a set-up");
        Wrong("""{ "lab": "beaker, beaker, beaker, beaker, beaker, beaker, beaker" }""", "up to 6 fit");
        Wrong("""{ "lab": "heating", "steps": [{}, {}, {}, {}, {}] }""", "it has 4 steps");
        Assert.Equal("distillation", LabView.Read("Simple distillation").SetUp!.Name);
        Assert.Equal("conical flask", LabView.Read("flask").Pieces[0].Name);
    }

    [Fact]
    public void Every_set_up_has_a_note_for_each_step_and_its_pieces_stand_in_its_frame()
    {
        foreach (var s in LabSetUps.All)
        {
            Assert.Equal(Enumerable.Range(0, s.Notes.Count - 1), s.Parts.Select(p => p.Step).Distinct().OrderBy(x => x));
            foreach (var p in s.Parts) Assert.True(p.To.X >= s.Frame.L - 1 && p.To.X <= s.Frame.R + 1 && p.To.Y >= s.Frame.T - 1 && p.To.Y <= s.Frame.B + 5, $"{s.Name}: {p.Name} is not in the frame");
        }
        // The bulb of the thermometer is level with the side arm, and cooling water goes in low and out high.
        Assert.Equal(18, LabSetUps.Pieces.Select(p => p.Name).Distinct().Count());
    }

    // ------------------------------------------------------------------------------------------------ the voice and the maths notation

    [Theory]
    [InlineData("H2O", "H two O")]
    [InlineData("CO2", "C O two")]
    [InlineData("NaCl", "N A C L")]
    [InlineData("SO4^2-", "sulfate two minus")]
    [InlineData("SO₄²⁻", "sulfate two minus")]
    [InlineData("Fe^3+", "F E three plus")]
    [InlineData("Na+", "N A plus")]
    [InlineData("NO3^-", "N O three minus")]
    [InlineData("NH4+", "N H four plus")]
    [InlineData("Ca(OH)2", "C A, O H twice")]
    [InlineData("Al2(SO4)3", "A L two, S O four, three times")]
    [InlineData("(NH4)2SO4", "N H four twice, S O four")]
    [InlineData("[Cu(NH3)4]^2+", "C U, N H three, four times, two plus")]
    [InlineData("CuSO4.5H2O", "C U S O four dot five H two O")]
    [InlineData("C12H22O11", "C twelve H twenty-two O eleven")]
    [InlineData("2H2O", "two H two O")]
    [InlineData("NaCl(aq)", "N A C L aqueous")]
    [InlineData("O2", "O two")]
    [InlineData("e^-", "one electron")]
    [InlineData("2H2 + O2 -> 2H2O", "two H two plus O two gives two H two O")]
    [InlineData("N2 + 3H2 <=> 2NH3", "N two plus three H two is in equilibrium with two N H three")]
    [InlineData("CaCO3 ->[heat] CaO + CO2", "C A C O three gives, with heat, C A O plus C O two")]
    [InlineData("Zn -> Zn^2+ + 2e^-", "Z N gives Z N two plus, plus two electrons")]
    [InlineData("Ag+(aq) + Cl-(aq) -> AgCl(s)", "A G plus aqueous, plus C L minus aqueous, gives A G C L solid")]
    public void Formulae_are_said_as_chemists_say_them(string code, string said)
    {
        Assert.Equal(said, SpokenCode.Say(code));
        Assert.Equal("It is " + said + ".", new VoiceLayer { ReadCode = true }.Spoken($"It is `{code}`."));
    }

    [Theory]
    [InlineData("P₁")]
    [InlineData("a² + b²")]
    [InlineData("x -> x + 1")]
    [InlineData("NaN")]
    [InlineData("CPU")]
    [InlineData("SHA256")]
    [InlineData("var x = 2")]
    [InlineData("C4")]
    [InlineData("n")]
    [InlineData("O(n^2)")]
    [InlineData("I²R")]
    public void Code_and_maths_stay_what_they_are(string code) => Assert.Null(SpokenChemistry.OfShown(code));

    [Fact]
    public void Narration_with_formulae_is_said_right_and_shown_as_it_was_written()
    {
        string scenes = $$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{Scene("""{ "equation": "CO + H2O <=> CO2 + H2" }""", "Water, H2O, meets CO. Now 2H2 + O2 -> 2H2O burns (see H2O). Is SO4^2- an ion? No, NaCl has Na+ and Cl- ions.")}}, { "kind": "card", "title": "T", "narration": "Then H2O again, but NO word is changed." } ] }""";
        var c = VideoComposition.FromJson(scenes);
        Assert.Equal("Water, `H2O`, meets `CO`. Now `2H2 + O2 -> 2H2O` burns (see `H2O`). Is `SO4^2-` an ion? No, `NaCl` has `Na+` and `Cl-` ions.", c.Scenes[0].Narration);
        Assert.Equal("Then `H2O` again, but NO word is changed.", c.Scenes[1].Narration);
        Assert.Contains("Water, H two O, meets C O.", new VoiceLayer { ReadCode = true }.Spoken(c.Scenes[0].Narration!));
        // The author's own way of saying one comes first.
        Assert.Contains("Then water again", new VoiceLayer { ReadCode = true, Pronounce = new() { ["H2O"] = "water" } }.Spoken(c.Scenes[1].Narration!));
        // Reading it again changes nothing, and a video without chemistry is left alone.
        Assert.Equal(c.Scenes[0].Narration, VideoComposition.FromJson(c.ToJson()).Scenes[0].Narration);
        Assert.Equal("Drink H2O.", VideoComposition.FromJson("""{ "schema": "clicktrail.video.v1", "scenes": [ { "kind": "card", "title": "T", "narration": "Drink H2O." } ] }""").Scenes[0].Narration);
        Assert.Contains(VoiceWords.Find(VideoComposition.FromJson("""{ "schema": "clicktrail.video.v1", "scenes": [ { "kind": "card", "title": "T", "narration": "Drink H2O." } ] }""")), d => d.Word == "H2O" && d.Say == "H two O");
    }

    [Fact]
    public void The_maths_notation_knows_formulae()
    {
        Assert.Equal("H₂O", SpokenMath.Shown(@"\ce{H2O}"));
        Assert.Equal("H two O", SpokenMath.Say(@"\ce{H2O}"));
        Assert.Equal("sulfate two minus", SpokenMath.Say(@"\ce{SO4^{2-}}"));
        Assert.Equal("2H₂ + O₂ → 2H₂O", SpokenMath.Shown(@"\ce{2H2 + O2 -> 2H2O}"));
        Assert.Contains("C twelve", SpokenMath.Say(@"M = \ce{C12H22O11}"));
        Assert.Contains("there is no element Xx", MathNotation.Problem(@"\ce{Xx2}"));
        Assert.Null(MathNotation.Problem(@"\ce{N2 + 3H2 <=>[Fe][450 °C] 2NH3}"));
        var c = VideoComposition.FromJson("""{ "schema": "clicktrail.video.v1", "scenes": [ { "kind": "card", "title": "T", "narration": "Water is $\\ce{H2O}$ here." } ] }""");
        Assert.Equal("Water is `H₂O` here.", c.Scenes[0].Narration);
        Assert.Equal("Water is H two O here.", new VoiceLayer { ReadCode = true }.Spoken(c.Scenes[0].Narration!));
    }

    [Fact]
    public void The_guide_has_no_long_lines()
    {
        Assert.Equal("  one two\n  three", ChemText.Folded("  one two three", 9));
        Assert.All(new ChemistryFamily().Guide.Split('\n'), line => Assert.True(line.TrimEnd().Length <= 150, line));
    }

    // ------------------------------------------------------------------------------------------------ every picture

    public static TheoryData<string> Samples() => new()
    {
        """{ "formula": "CuSO4.5H2O", "name": "hydrated copper(II) sulfate" }""",
        """{ "formula": "[Cu(NH3)4]^2+" }""",
        """{ "formula": "SO4^2-", "name": "the sulfate ion" }""",
        """{ "formula": "Ca(OH)2", "mass": true }""",
        """{ "formula": "CuSO4.5H2O", "mass": true, "places": 1 }""",
        """{ "equation": "CH4 + O2 -> CO2 + H2O", "balance": true }""",
        """{ "equation": "MnO4^- + Fe^2+ + H^+ -> Mn^2+ + Fe^3+ + H2O", "balance": true }""",
        """{ "equation": "N2(g) + 3H2(g) <=>[Fe][450 °C, 200 atm] 2NH3(g)", "count": true }""",
        """{ "equation": "CaCO3(s) + 2HCl(aq) -> CaCl2(aq) + H2O(l) + CO2(g) ^" }""",
        """{ "atom": "Na" }""", """{ "atom": "Cl^-" }""", """{ "atom": "Fe" }""", """{ "atom": "U" }""",
        """{ "bond": "NaCl" }""", """{ "bond": "MgCl2" }""", """{ "bond": "Al2O3" }""",
        """{ "bond": "H2O" }""", """{ "bond": "CO2" }""", """{ "bond": "N2" }""", """{ "bond": "NH4^+" }""", """{ "bond": "C2H4" }""", """{ "bond": "SF6" }""", """{ "bond": "OH^-" }""",
        """{ "orbitals": "Fe" }""", """{ "orbitals": "Cr" }""", """{ "orbitals": "Cu^2+" }""", """{ "orbitals": "Pt" }""", """{ "orbitals": "Og" }""", """{ "orbitals": "He" }""",
        """{ "amounts": { "given": ["2.4 g Mg"], "find": "g MgO", "equation": "2Mg + O2 -> 2MgO" } }""",
        """{ "amounts": { "given": ["25.0 cm3 HCl", "0.100 mol/dm3 HCl", "20.0 cm3 NaOH"], "find": "mol/dm3 NaOH", "equation": "HCl + NaOH -> NaCl + H2O" } }""",
        """{ "amounts": { "given": ["2.4 g Mg", "1.0 g O2"], "find": "g MgO", "equation": "2Mg + O2 -> 2MgO" }, "places": 1 }""",
        """{ "amounts": { "find": "g/mol CuSO4.5H2O" } }""",
        """{ "energy": { "reactants": "N2 + 3H2", "products": "2NH3", "change": "-92 kJ/mol", "activation": "335", "catalyst": "150", "with": "Fe" } }""",
        """{ "energy": { "reactants": "CaCO3(s)", "products": "CaO(s) + CO2(g)", "change": "178 kJ/mol" } }""",
        """{ "energy": { "change": "exothermic", "catalyst": "yes" } }""", """{ "energy": { "change": "endothermic", "activation": "200" } }""",
        """{ "structure": "ethanol" }""", """{ "structure": "ethanol", "style": "atoms" }""", """{ "structure": "acetylsalicylic acid", "groups": ["all"] }""", """{ "structure": "glycine", "groups": ["amine", "carboxyl"], "style": "atoms" }""",
        """{ "structure": "water" }""", """{ "structure": "ammonia" }""", """{ "structure": "methane" }""", """{ "structure": "caffeine" }""", """{ "structure": "carboxyl" }""", """{ "structure": "glucose" }""", """{ "structure": "C[C@]" }""".Replace("C[C@]", "FC(^Cl)(_Br)[H]"), """{ "structure": "phenol", "steps": [{ "light": "hydroxyl" }, { "light": "C1 C2", "note": "The ring next to it" }] }""",
        """{ "structure": "[Na+].[Cl-]" }""", """{ "structure": "methylpropane", "style": "atoms" }""", """{ "structure": "C[N+](C)(C)CCO" }""",
        """{ "structure": "[OH-].CBr", "steps": [{ "arrows": ["O1 -> C1", "C1-Br1 -> Br1"] }] }""",
        """{ "structure": "C=C.[H]Br", "steps": [{ "arrows": ["C1-C2 -> C2-H1", "H1-Br1 -> Br1"] }, { "arrows": ["Br1 -> C1"] }] }""",
        """{ "structure": "[OH-].[H]CC(Br)C", "name": "elimination", "steps": [{ "arrows": ["O1 -> H1", "H1-C1 -> C1-C2", "C2-Br1 -> Br1"] }] }""",
        """{ "lab": "distillation" }""", """{ "lab": "reflux" }""", """{ "lab": "titration", "contents": { "burette": "HCl(aq)", "conical flask": "NaOH(aq)" } }""", """{ "lab": "gas over water", "contents": { "gas jar": "H2" } }""",
        """{ "lab": "gas syringe" }""", """{ "lab": "heating" }""", """{ "lab": "filtration" }""", """{ "lab": "beaker, conical flask, round flask" }""", """{ "lab": "test tube, measuring cylinder, burette, pipette, condenser, burner" }""",
        """{ "lab": "tripod, stand, thermometer, funnel" }""", """{ "lab": "gas jar, trough, crucible, evaporating dish, gas syringe" }""",
        """{ "table": true }""", """{ "table": true, "steps": [{ "light": "group 1" }, { "light": "noble gas" }, { "open": "Fe" }, { "open": "Og" }, { "light": "period 6" }] }""",
    };

    [Theory]
    [MemberData(nameof(Samples))]
    public async Task Every_picture_is_whole_and_calm_wide_and_upright(string part) => await FamilyCheck.AllAsync(new[] { Scene(part) }, uprightToo: true);
}
