using System.Globalization;

namespace ClickTrail.Core.Video;

public sealed partial class Chemistry
{
    /// <summary>An atom or ion with its electron shells: "Na", "Cl^-".</summary>
    public string? Atom { get; set; }
    /// <summary>A dot-and-cross diagram: "NaCl" (electrons go over), "H2O" (electrons are shared).</summary>
    public string? Bond { get; set; }
}

/// <summary>An ion as it is typed: "Fe^3+".</summary>
internal readonly record struct ChemicalIon(string Symbol, int Charge)
{
    public override string ToString() => $"{Symbol}^{(Math.Abs(Charge) == 1 ? "" : Math.Abs(Charge).ToString(CultureInfo.InvariantCulture))}{(Charge > 0 ? "+" : "-")}";
}

/// <summary>An atom's shells, filled electron by electron.</summary>
internal sealed class AtomView : ChemistryView
{
    public override string Name => "atom";
    public override string Guide => """
        atom: "Na" (or an ion, "Cl^-"): its shells are filled electron by electron, one shell with each step, and the outer electrons are lit at the end.
        """.TrimEnd();
    public override bool In(Chemistry c) => c.Atom is not null;

    /// <summary>An atom or an ion on its own; or what is wrong.</summary>
    internal static (ChemicalElement? Element, int Charge, string? Problem) Read(string? text, string setting)
    {
        if (PeriodicTable.Find(text) is { } named) return (named, 0, null);
        if (ChemicalFormula.Problem(text) is { } wrong) return (null, 0, $"\"{setting}\": {wrong}");
        var f = ChemicalFormula.Parse(text!);
        if (f.Electron || f.Units is not [{ Pieces: [{ Element: { } e, Count: 1 }] }]) return (null, 0, $"\"{setting}\": \"{text}\" is not one atom: write an element (Na) or its ion (Na^+){(setting == "atom" ? "; molecules and salts go in \"bond\"" : "")}.");
        if (f.Charge >= e.Number) return (null, 0, $"\"{setting}\": {f.Shown} has no electrons left to show.");
        // Chemistry stops at the noble gas before an element, and at the one after it.
        if (PeriodicTable.Loses(e) is var most && f.Charge > most) return (null, 0, $"\"{setting}\": {e.Name.ToLowerInvariant()} has {ChemText.Count(most, "electron")} outside a full noble gas and loses no more than {(most == 1 ? "that one" : "those")}: {new ChemicalIon(e.Symbol, most)}.");
        if (f.Charge < 0 && PeriodicTable.Takes(e) is var room && -f.Charge > room)
            return (null, 0, room == 0 ? $"\"{setting}\": {e.Name.ToLowerInvariant()} {(e.Metal ? "is a metal: it loses electrons, so the charge of its ion is above 0" : "forms no ion with a charge below 0")}." : $"\"{setting}\": {e.Name.ToLowerInvariant()} takes in {ChemText.Count(room, "electron")} at most: {new ChemicalIon(e.Symbol, -room)}.");
        return (e, f.Charge, null);
    }

    internal static string Ion(ChemicalElement e, int charge) => e.Symbol + (charge == 0 ? "" : $"^{Charge(charge)}^");

    /// <summary>The noble gas with the same number of electrons, when an ion's are arranged like it.</summary>
    internal static ChemicalElement? Like(ChemicalElement e, int charge) => charge == 0 ? null : PeriodicTable.All.FirstOrDefault(g => g.Group == 18 && g.Number == e.Number - charge && PeriodicTable.Electrons(g).SequenceEqual(PeriodicTable.Electrons(e, charge)));

    public override IEnumerable<string> Problems(Chemistry c)
    {
        var (e, charge, wrong) = Read(c.Atom, "atom");
        if (wrong is not null) { yield return wrong; yield break; }
        foreach (var more in TooMany(c, PeriodicTable.Shells(e!, charge).Count + 1)) yield return more;
    }

    private static string Outer(ChemicalElement e, int charge, IReadOnlyList<int> shells)
    {
        if (Like(e, charge) is { } gas) return $"{(charge > 0 ? $"{ChemText.Count(charge, "electron")} lost" : $"{ChemText.Count(-charge, "electron")} gained")}: the same arrangement as {gas.Name.ToLowerInvariant()}.";
        if (charge != 0) return $"{(charge > 0 ? $"{ChemText.Count(charge, "electron")} lost" : $"{ChemText.Count(-charge, "electron")} gained")}.";
        if (e.Group == 18) return "The outer shell is full: it does not react easily.";
        return $"{ChemText.Count(shells[^1], "electron")} in the outer shell{(e.Group is <= 2 or >= 13 ? $": group {e.Group}" : "")}.";
    }

    public override string? Describe(Chemistry c)
    {
        var (e, charge, _) = Read(c.Atom, "atom");
        var shells = PeriodicTable.Shells(e!, charge);
        return $"{(charge == 0 ? $"An atom of {e!.Name.ToLowerInvariant()}" : $"The ion {ChemicalFormula.Parse(c.Atom!).Shown}")} with its electrons in shells: {string.Join(", ", shells)}. {Outer(e!, charge, shells)}";
    }

    /// <summary>Where the electrons of a shell stand, as angles (0 is to the right, 90 down): up to eight as pairs on four sides, more of them spread evenly.</summary>
    internal static IReadOnlyList<double> Angles(int count, double pair)
    {
        if (count > 8) return Enumerable.Range(0, count).Select(k => -90 + 360.0 * k / count).ToList();
        if (count == 2) return new[] { -90 - pair, -90 + pair };
        return Enumerable.Range(0, count).Select(k =>
        {
            double side = -90 + 90 * (k % 4);
            return count > k % 4 + 4 ? side + (k < 4 ? -pair : pair) : side;
        }).ToList();
    }

    public override ScenePlan Plan(Chemistry c, PlanInput input)
    {
        var (e, charge, _) = Read(c.Atom, "atom");
        var shells = PeriodicTable.Shells(e!, charge);
        int n = shells.Count;
        var sheet = input.Tall ? new FigureSheet(900, 1130) : new FigureSheet();
        double cx = input.Tall ? 450 : 430, cy = input.Tall ? 400 : 410, most = input.Tall ? 385 : 390, core = n <= 4 ? 60 : 44, gap = Math.Min(92, (most - core - 14) / n), dot = Math.Min(26, Math.Max(12, gap * 0.36));
        var at = Times(c, input, n + 1, 1.9);
        var rings = new List<Figure>();
        for (int k = 0; k < n; k++)
        {
            double r = core + gap * (k + 1);
            var ring = sheet.Box(cx, cy, r * 2, r * 2, "", "none", "line");
            (ring.Shape, ring.Thick) = ("circle", 2);
            ring.Show(Math.Max(0, at[k] - 0.2), "fade", 0.3);
            rings.Add(ring);
        }
        var nucleus = sheet.Box(cx, cy, core * 2 - 8, core * 2 - 8, $"{e!.Number}+", "warn-soft", "warn", "ink", n <= 4 ? 36 : 27);
        (nucleus.Shape, nucleus.Font, nucleus.Pad) = ("circle", "semibold", 4);
        double left = input.Tall ? 60 : 910, wide = input.Tall ? 780 : 640, top = input.Tall ? 850 : 120;
        string called = charge == 0 ? e.Name : PeriodicTable.IonName(e, charge);
        Words(sheet, left, top, wide, $"{char.ToUpperInvariant(called[0])}{called[1..]}, {Ion(e, charge)}", 46, "ink", "left");
        sheet.Label(left, top + 56, wide, $"{ChemText.Count(e.Number, "proton")} (+) in the nucleus, {ChemText.Count(e.Number - charge, "electron")} (−) around it", 27, "soft", "left");
        // One line for each shell in a wide picture; upright, only the arrangement.
        double line = Math.Min(56, 330.0 / n);
        var arranged = sheet.Label(left, input.Tall ? top + 126 : top + 160 + line * n + 34, wide, "", 58, "accent", "left", "semibold");
        for (int k = 0; k < n; k++)
        {
            double r = core + gap * (k + 1), each = Math.Min(0.17, 1.5 / shells[k]), pair = dot * 0.68 / r * 180 / Math.PI;
            var angles = Angles(shells[k], pair);
            var order = shells[k] > 8 ? Enumerable.Range(0, shells[k]).ToList() : Enumerable.Range(0, shells[k]).ToList();
            foreach (int i in order)
            {
                double a = angles[i] * Math.PI / 180;
                var electron = sheet.Box(cx + r * Math.Cos(a), cy + r * Math.Sin(a), dot, dot, "", "accent", "none");
                electron.Shape = "circle";
                electron.Show(at[k] + each * i, "pop", 0.25);
                if (k == n - 1) electron.Pulse(at[n] + 0.03 * i, 1.5);
            }
            arranged.Say(at[k] + each * shells[k] * 0.5, string.Join(", ", shells.Take(k + 1)));
            if (!input.Tall)
                sheet.Label(left, top + 150 + line * k, wide, $"Shell {k + 1}: {ChemText.Count(shells[k], "electron")}{(shells[k] == 2 * (k + 1) * (k + 1) ? ", full" : "")}", Math.Min(30, line * 0.62), "ink", "left").Show(at[k]);
        }
        rings[^1].Paint(at[n], edge: "accent", thick: 5);
        var last = sheet.Label(left, input.Tall ? top + 206 : top + 160 + line * n + 104, wide, Note(c, n) ?? Outer(e, charge, shells), 29, "ink", "left", lines: 2);
        last.Show(at[n]);
        return new FigurePlan(sheet) { Steps = at, End = at[n] + 0.9 };
    }
}

/// <summary>A dot-and-cross diagram: ions that form as electrons go over, or a molecule whose atoms share them.</summary>
internal sealed class BondView : ChemistryView
{
    public override string Name => "bond";
    public override string Guide => """
        bond: "NaCl" or "H2O": a dot-and-cross diagram, worked out from the outer electrons. A metal with a non-metal: the electrons go over and ions form;
        non-metals: the atoms come together and share pairs (single, double, triple bonds, lone pairs). For salts of two elements, and molecules with
        one atom in the middle or two alike (CO2, NH3, C2H4, N2).
        """.TrimEnd();
    public override bool In(Chemistry c) => c.Bond is not null;

    /// <summary>What a salt's atoms give and take.</summary>
    internal sealed record Ionic(ChemicalElement Metal, int Metals, int Gives, ChemicalElement Other, int Others, int Takes);

    /// <summary>A bond of a molecule: between two of its atoms, how many pairs, and how many of its electrons the first atom gives.</summary>
    internal sealed record Pairing(int A, int B, int Order, int FromA);

    /// <param name="Lone">Each atom's pairs that are not shared.</param>
    /// <param name="Extra">Electrons that a charge below 0 brings, and the atom they are on.</param>
    internal sealed record Molecule(IReadOnlyList<ChemicalElement> Atoms, IReadOnlyList<Pairing> Bonds, IReadOnlyList<int> Lone, int Charge, int Extra);

    private static int Gcd(int a, int b) => b == 0 ? a : Gcd(b, a % b);

    internal static (Ionic? Ions, Molecule? Shared, string? Problem) Work(string? text)
    {
        if (ChemicalFormula.Problem(text) is { } wrong) return (null, null, $"\"bond\": {wrong}");
        var f = ChemicalFormula.Parse(text!);
        string shown = f.Shown;
        (Ionic?, Molecule?, string?) No(string why) => (null, null, $"\"bond\": {why}");
        if (f.Electron || f.Units.Count > 1 || f.State is not null) return No($"{shown} is not a salt or a molecule: write its formula alone, such as NaCl or H2O.");
        var atoms = f.Atoms;
        int total = atoms.Sum(a => a.Count);
        if (total < 2) return No($"{shown} is one atom: show it with \"atom\", or write what it forms, such as NaCl.");
        if (atoms.Any(a => a.Element.Group is null or (>= 3 and <= 12))) return No($"{atoms.First(a => a.Element.Group is null or (>= 3 and <= 12)).Element.Name.ToLowerInvariant()} can give different numbers of electrons: only elements of groups 1, 2 and 13 to 18 are worked out.");
        if (atoms.FirstOrDefault(a => a.Element.Group == 18).Element is { } noble) return No($"{noble.Name.ToLowerInvariant()} has a full outer shell: it is not in a simple bond.");
        bool Shares(ChemicalElement m) => m.Symbol is "Be" or "Al" && atoms.Any(a => a.Element.Symbol is "Cl" or "Br" or "I");
        var metals = atoms.Where(a => a.Element.Metal && !Shares(a.Element)).ToList();
        if (metals.Count > 0)
        {
            var others = atoms.Where(a => !a.Element.Metal).ToList();
            if (metals.Count > 1 || others.Count != 1 || f.Charge != 0) return No($"a salt is shown with two elements, a metal and a non-metal, such as MgCl2; {shown} has {(others.Count == 0 ? "only metals" : f.Charge != 0 ? "a charge" : "more")}.");
            int gives = PeriodicTable.Outer(metals[0].Element), takes = others[0].Element.Symbol == "H" ? 1 : 8 - PeriodicTable.Outer(others[0].Element);
            if (metals[0].Element.Group > 13) return No($"{metals[0].Element.Name.ToLowerInvariant()} can give different numbers of electrons: use an element of groups 1, 2 or 13.");
            if (others[0].Element.Group < 15 && others[0].Element.Symbol != "H") return No($"{others[0].Element.Name.ToLowerInvariant()} does not take electrons in a simple salt.");
            int g = Gcd(gives, takes);
            var (m, x) = (metals[0], others[0]);
            if (m.Count * gives != x.Count * takes)
                return No($"{m.Element.Symbol} gives {gives} and {x.Element.Symbol} takes {takes}: the salt is {m.Element.Symbol}{(takes / g > 1 ? takes / g : "")}{x.Element.Symbol}{(gives / g > 1 ? gives / g : "")}, not {f.Short}.");
            if (total > 5) return No($"{shown} has more than 5 atoms: write the smallest formula of the salt.");
            return (new Ionic(m.Element, m.Count, gives, x.Element, x.Count, takes), null, null);
        }
        return Share(f, atoms, shown) is { } made ? (null, made, null)
            : No($"the electrons of {shown} do not pair up in a simple way (one atom in the middle with others around it, or two alike): draw it with \"structure\".");
    }

    private static int Needs(ChemicalElement e) => e.Symbol == "H" ? 1 : PeriodicTable.Outer(e) is var v && v < 4 ? v : 8 - v;

    private static Molecule? Share(ChemicalFormula f, IReadOnlyList<(ChemicalElement Element, int Count)> atoms, string shown)
    {
        // Carbon monoxide: two pairs as usual, and a third that oxygen gives alone.
        if (f.Charge == 0 && f.Short is "CO" && atoms.Count == 2)
            return new Molecule(new[] { atoms[0].Element, atoms[1].Element }, new[] { new Pairing(0, 1, 3, 2) }, new[] { 1, 1 }, 0, 0);
        int extra = Math.Max(0, -f.Charge), missing = Math.Max(0, f.Charge);
        // Two atoms alike in the middle: C2H4, N2, H2O2.
        var twins = atoms.Where(a => a.Count == 2 && a.Element.Symbol != "H").OrderByDescending(a => Needs(a.Element)).ToList();
        if (atoms is [{ Element.Symbol: "H", Count: 2 }] && f.Charge == 0) return new Molecule(new[] { atoms[0].Element, atoms[0].Element }, new[] { new Pairing(0, 1, 1, 1) }, new[] { 0, 0 }, 0, 0);
        if (atoms is [{ Count: 1 } a0, { Count: 1 } a1])
        {
            // The electron of a charge goes to the atom that needs more.
            var (p, q) = Needs(a0.Element) >= Needs(a1.Element) ? (a0.Element, a1.Element) : (a1.Element, a0.Element);
            int order = Needs(p) - extra;
            if (missing > 0 || order != Needs(q) || order is < 1 or > 3) return null;
            int Alone(ChemicalElement e, int more) => e.Symbol == "H" ? 0 : (PeriodicTable.Outer(e) + more - order) / 2;
            return new Molecule(new[] { p, q }, new[] { new Pairing(0, 1, order, order) }, new[] { Alone(p, extra), Alone(q, 0) }, f.Charge, extra);
        }
        if (twins.Count > 0 && f.Charge == 0 && atoms.Where(a => a.Element != twins[0].Element).All(a => a.Count % 2 == 0 && Needs(a.Element) == 1))
        {
            var middle = twins[0].Element;
            var around = atoms.Where(a => a.Element != middle).SelectMany(a => Enumerable.Repeat(a.Element, a.Count / 2)).ToList();
            int order = Needs(middle) - around.Count;
            if (order is >= 1 and <= 3 && around.Count <= 3)
            {
                var all = new List<ChemicalElement> { middle, middle };
                var bonds = new List<Pairing> { new(0, 1, order, order) };
                foreach (int side in new[] { 0, 1 })
                    foreach (var e in around) { all.Add(e); bonds.Add(new Pairing(side, all.Count - 1, 1, 1)); }
                int own = (PeriodicTable.Outer(middle) - Needs(middle)) / 2;
                return new Molecule(all, bonds, all.Select((e, i) => i < 2 ? own : e.Symbol == "H" ? 0 : (PeriodicTable.Outer(e) - 1) / 2).ToList(), 0, 0);
            }
        }
        var centre = atoms.Where(a => a.Count == 1 && a.Element.Symbol != "H").OrderByDescending(a => Needs(a.Element)).ThenByDescending(a => a.Element.Period).FirstOrDefault();
        if (centre.Element is not { } mid) return null;
        var ends = atoms.Where(a => a.Element != mid).SelectMany(a => Enumerable.Repeat(a.Element, a.Count)).ToList();
        if (ends.Count is < 2 or > 6) return null;
        int shared = ends.Sum(Needs), has = PeriodicTable.Outer(mid) + extra - missing;
        if (missing > 0 && ends.Any(e => e.Symbol != "H")) return null;
        int left = has - shared;
        bool full = shared * 2 + left == 8 || mid.Symbol is "B" or "Be" or "Al" && left == 0 || mid.Period >= 3 && left >= 0;
        if (left < 0 || left % 2 != 0 || !full || ends.Any(e => Needs(e) > 3)) return null;
        var list = new List<ChemicalElement> { mid };
        var pairs = new List<Pairing>();
        for (int k = 0; k < ends.Count; k++)
        {
            list.Add(ends[k]);
            // Each charge above 0 is a hydrogen ion that came without an electron: the middle atom gives both.
            pairs.Add(new Pairing(0, k + 1, Needs(ends[k]), k >= ends.Count - missing ? 2 : Needs(ends[k])));
        }
        return new Molecule(list, pairs, list.Select((e, i) => i == 0 ? left / 2 : e.Symbol == "H" ? 0 : (PeriodicTable.Outer(e) - Needs(e)) / 2).ToList(), f.Charge, extra);
    }

    public override IEnumerable<string> Problems(Chemistry c)
    {
        var (ions, shared, wrong) = Work(c.Bond);
        if (wrong is not null) { yield return wrong; yield break; }
        foreach (var more in TooMany(c, ions is not null ? 3 : Texts(shared!).Count)) yield return more;
    }

    private static string Low(string name) => name.ToLowerInvariant();

    private static IReadOnlyList<string> Texts(Molecule m)
    {
        var kinds = m.Atoms.Distinct().ToList();
        int Has(int atom) => m.Bonds.Where(b => b.A == atom || b.B == atom).Sum(b => b.Order) * 2 + m.Lone[atom] * 2;
        var texts = new List<string>
        {
            "Outer electrons: " + List(kinds.Select(e => $"{Low(e.Name)} {PeriodicTable.Outer(e)}").ToList()) + (m.Extra > 0 ? $", and {m.Extra} more from the charge" : "") + ".",
            "The atoms come together and share electrons.",
        };
        var orders = m.Bonds.GroupBy(b => b.Order).OrderBy(g => g.Key).Select(g => ChemText.Count(g.Count(), g.Key switch { 1 => "single bond", 2 => "double bond", _ => "triple bond" })).ToList();
        int pairs = m.Bonds.Sum(b => b.Order);
        texts.Add($"{ChemText.Count(pairs, "shared pair")}: {List(orders)}{(m.Bonds.Any(b => b.FromA != b.Order) ? "; both electrons of one pair come from " + Low((m.Atoms[0].Symbol == "C" ? m.Atoms[1] : m.Atoms[0]).Name) : "")}.");
        if (m.Lone.Sum() is > 0 and var lone) texts.Add($"{ChemText.Count(lone, "pair")} {(lone == 1 ? "is" : "are")} not shared: {(lone == 1 ? "a lone pair" : "lone pairs")}.");
        var odd = m.Atoms.Select((e, i) => (e, n: Has(i))).Where(x => x.n != (x.e.Symbol == "H" ? 2 : 8)).Select(x => (x.e, x.n)).Distinct().ToList();
        bool hydrogen = kinds.Any(e => e.Symbol == "H"), others = kinds.Any(e => e.Symbol != "H");
        texts.Add(odd.Count > 0 ? $"{odd[0].e.Name} has {odd[0].n} electrons around it: {(odd[0].n < 8 ? "fewer" : "more")} than 8; the others are full."
            : $"Every outer shell is full now: {(hydrogen && others ? "2 for hydrogen, 8 for the others" : hydrogen ? "2 for hydrogen" : "8 each")}.");
        return texts;
    }

    public override string? Describe(Chemistry c)
    {
        var (ions, shared, _) = Work(c.Bond);
        string shown = ChemicalFormula.Parse(c.Bond!).Shown;
        return ions is { } i
            ? $"A dot-and-cross diagram of {shown}: each {Low(i.Metal.Name)} atom gives {ChemText.Count(i.Gives, "electron")} and each {Low(i.Other.Name)} atom takes {i.Takes}, so that ions form."
            : $"A dot-and-cross diagram of {shown}. {string.Join(" ", Texts(shared!).Skip(2))}";
    }

    // ------------------------------------------------------------------------------------------------ the picture

    private static Figure Electron(FigureSheet sheet, double x, double y, int look, double d)
    {
        Figure f;
        if (look == 1) f = sheet.Path(x, y, d * 0.95, d * 0.95, "M0,0 L10,10 M10,0 L0,10", 10, 10, "c2", "none", 4.5);
        else if (look == 3) f = sheet.Path(x, y, d * 1.1, d, "M5,0 L10,10 L0,10 Z", 10, 10, "none", "c4", 1);
        else
        {
            f = sheet.Box(x, y, d, d, "", look == 0 ? "c1" : "none", look == 0 ? "none" : "c3");
            (f.Shape, f.Thick) = ("circle", look == 0 ? 0 : 4);
        }
        f.Layer = 3;
        return f;
    }

    private static void Legend(FigureSheet sheet, IReadOnlyList<(int Look, string Words)> items, double y)
    {
        double size = 26;
        static double One(string words) => ChemText.Width(words, 26, strong: false) + 20;
        // Three do not stand beside each other in an upright picture.
        var rows = sheet.Width < 1000 && items.Count > 2 ? new[] { items.Take(2).ToList(), items.Skip(2).ToList() } : new[] { items.ToList() };
        if (rows.Length > 1) y -= 22;
        foreach (var row in rows)
        {
            double x = sheet.Width / 2 - (row.Sum(i => One(i.Words) + 36) + 34 * (row.Count - 1)) / 2;
            foreach (var (look, words) in row)
            {
                Electron(sheet, x + 14, y, look, 20);
                sheet.Label(x + 36, y, One(words), words, size, "soft", "left");
                x += One(words) + 70;
            }
            y += 44;
        }
    }

    public override ScenePlan Plan(Chemistry c, PlanInput input)
    {
        var (ions, shared, _) = Work(c.Bond);
        return ions is not null ? IonicPlan(c, ions, input) : SharedPlan(c, shared!, input);
    }

    private static void Line(Chemistry c, FigureSheet sheet, double y, double[] at, IReadOnlyList<string> texts)
    {
        for (int k = 0; k < at.Length; k++)
        {
            var words = Words(sheet, sheet.Width / 2, y, sheet.Width - 80, Note(c, k) is { } note ? Plain(note) : texts[k], 30, "ink", font: "regular", lines: sheet.Width < 1000 ? 2 : 1);
            words.Show(at[k] + 0.1);
            if (k + 1 < at.Length) words.Hide(at[k + 1], 0.2);
        }
    }

    private static ScenePlan IonicPlan(Chemistry c, Ionic s, PlanInput input)
    {
        // The one there are more of stands on the outside.
        var row = new List<bool>();
        int m = s.Metals, x = s.Others;
        bool metal = m >= x;
        while (m + x > 0)
        {
            if (metal && m == 0 || !metal && x == 0) metal = !metal;
            row.Add(metal);
            if (metal) m--; else x--;
            metal = !metal;
        }
        int n = row.Count;
        var sheet = input.Tall ? new FigureSheet(900, 1130) : new FigureSheet();
        bool down = input.Tall && n > 2;
        double R = down ? Math.Min(120, 780.0 / n / 2 - 22) : Math.Min(input.Tall ? 125 : 150, ((sheet.Width - 110) / n - 132) / 2), step = down ? 800.0 / n : Math.Min(R * 2 + 170, (sheet.Width - 110) / n), dot = Math.Max(17, R * 0.17), symbol = R * 0.5;
        double cx = sheet.Width / 2, cy = down ? 440 : input.Tall ? 430 : 330;
        (double X, double Y) Place(int k) => down ? (cx - 60, cy + (k - (n - 1) / 2.0) * step) : (cx + (k - (n - 1) / 2.0) * step, cy);
        double pair = dot * 0.72 / R * 180 / Math.PI;
        var at = Times(c, input, 3, 1.8);
        (double X, double Y) On((double X, double Y) centre, double angle) => (centre.X + R * Math.Cos(angle * Math.PI / 180), centre.Y + R * Math.Sin(angle * Math.PI / 180));
        // The eight places of a full shell, in the order they are filled.
        var full = AtomView.Angles(8, pair);
        var free = new Dictionary<int, Queue<(double X, double Y)>>();
        var given = new List<(int From, Figure Electron)>();
        double when = at[0];
        for (int k = 0; k < n; k++)
        {
            var place = Place(k);
            var e = row[k] ? s.Metal : s.Other;
            var ring = sheet.Box(place.X, place.Y, R * 2, R * 2, "", "none", "line");
            (ring.Shape, ring.Thick) = ("circle", 3);
            if (row[k]) ring.Fade(at[2], 0, 0.5);
            sheet.Label(place.X, place.Y, R * 1.2, e.Symbol, symbol, "ink", font: "semibold");
            int has = PeriodicTable.Outer(e);
            bool hydrogen = e.Symbol == "H";
            var places = row[k] ? AtomView.Angles(has, pair) : hydrogen ? AtomView.Angles(2, pair) : full;
            for (int i = 0; i < has; i++)
            {
                var (ex, ey) = On(place, places[i]);
                var electron = Electron(sheet, ex, ey, row[k] ? 0 : 1, dot);
                electron.Show(when, "pop", 0.25);
                when += 0.09;
                if (row[k]) given.Add((k, electron));
            }
            if (!row[k]) free[k] = new Queue<(double X, double Y)>(places.Skip(has).Select(a => On(place, a)));
            // Its arrangement, before and after.
            int charge = row[k] ? s.Gives : -s.Takes;
            string before = string.Join(", ", PeriodicTable.Shells(e)), after = string.Join(", ", PeriodicTable.Shells(e, charge));
            var arranged = down ? sheet.Label(place.X + R + 80, place.Y + 14, 300, before, 30, "soft", "left") : sheet.Label(place.X, place.Y + R + 54, step, before, 30, "soft");
            arranged.Say(at[1] + 0.9, after.Length == 0 ? "no electrons" : after);
            // The brackets and the charge of the ion.
            double b = R + (down ? 14 : 26), lip = 16;
            foreach (int side in new[] { -1, 1 })
            {
                double bx = place.X + side * b;
                sheet.Path(bx - side * lip / 2, place.Y, lip, b * 2 - 10, side < 0 ? "M10,0 L0,0 L0,10 L10,10" : "M0,0 L10,0 L10,10 L0,10", 10, 10, "ink", "none", 4).Show(at[2] + 0.1);
            }
            sheet.Label(place.X + b + 8, place.Y - b + 20, 90, Charge(charge), 46, "accent", "left", "semibold").Show(at[2] + 0.35, "pop");
        }
        // Each electron goes to the nearest atom that still has room.
        double go = at[1];
        foreach (var (from, electron) in given)
        {
            int to = free.Where(q => q.Value.Count > 0).OrderBy(q => Math.Abs(q.Key - from)).ThenBy(q => q.Key).First().Key;
            var (tx, ty) = free[to].Dequeue();
            electron.Move(go, tx, ty, 0.9, 0.18);
            go += Math.Min(0.25, 1.2 / given.Count);
        }
        string give = $"{(s.Metals > 1 ? "Each " + Low(s.Metal.Name) : s.Metal.Name)} gives {ChemText.Count(s.Gives, "electron")}; {(s.Others > 1 ? "each " : "")}{Low(s.Other.Name)} takes {s.Takes}.";
        Line(c, sheet, input.Tall ? 930 : 660, at, new[]
        {
            $"Outer electrons: {Low(s.Metal.Name)} {PeriodicTable.Outer(s.Metal)}, {Low(s.Other.Name)} {PeriodicTable.Outer(s.Other)}.", give,
            $"Ions with full outer shells: {(s.Metals > 1 ? s.Metals : "")}{s.Metal.Symbol}^{Charge(s.Gives)}^ and {(s.Others > 1 ? s.Others : "")}{s.Other.Symbol}^{Charge(-s.Takes)}^. Opposite charges hold them together.",
        });
        Legend(sheet, new[] { (0, $"electron of {Low(s.Metal.Name)}"), (1, $"electron of {Low(s.Other.Name)}") }, input.Tall ? 1060 : 745);
        return new FigurePlan(sheet) { Steps = at, End = Math.Max(at[2] + 0.9, go + 0.9) };
    }

    private static ScenePlan SharedPlan(Chemistry c, Molecule m, PlanInput input)
    {
        var sheet = input.Tall ? new FigureSheet(900, 1130) : new FigureSheet();
        bool twins = m.Atoms.Count >= 2 && (m.Atoms.Count == 2 || m.Bonds[0].A == 0 && m.Bonds[0].B == 1 && m.Bonds.Skip(1).Any(b => b.A == 1));
        int around = twins ? (m.Atoms.Count - 2) / 2 : m.Atoms.Count - 1;
        double R = !twins && around >= 5 ? 150 : 125, small = !twins && around >= 5 ? 80 : 120;
        double Radius(int i) => i == 0 || twins && i == 1 ? m.Atoms[i].Symbol == "H" ? 100 : R : m.Atoms[i].Symbol == "H" ? Math.Min(82, small) : small;
        double Lens(int order) => order == 3 ? 74 : 64;
        // The way from each middle atom to the others (0 is to the right, 90 down).
        var ways = new double[m.Bonds.Count];
        for (int b = 0; b < m.Bonds.Count; b++)
        {
            if (twins) { int k = b == 0 ? 0 : (b - 1) % Math.Max(1, around); ways[b] = b == 0 ? 0 : (m.Bonds[b].A == 0 ? around switch { 1 => new[] { 180.0 }, 2 => new[] { 135.0, -135.0 }, _ => new[] { 180.0, 90.0, -90.0 } } : around switch { 1 => new[] { 0.0 }, 2 => new[] { 45.0, -45.0 }, _ => new[] { 0.0, 90.0, -90.0 } })[k]; continue; }
            ways[b] = around switch
            {
                2 => m.Lone[0] > 0 ? new[] { 142.0, 38.0 }[b] : new[] { 180.0, 0.0 }[b],
                3 => m.Lone[0] > 0 ? new[] { 180.0, 0.0, 90.0 }[b] : new[] { 150.0, 30.0, -90.0 }[b],
                4 => new[] { -90.0, 0.0, 90.0, 180.0 }[b],
                _ => -90 + 360.0 / around * b,
            };
        }
        var together = new (double X, double Y)[m.Atoms.Count];
        var apart = new (double X, double Y)[m.Atoms.Count];
        for (int b = 0; b < m.Bonds.Count; b++)
        {
            var bond = m.Bonds[b];
            double a = ways[b] * Math.PI / 180, d = Radius(bond.A) + Radius(bond.B) - Lens(bond.Order);
            together[bond.B] = (together[bond.A].X + d * Math.Cos(a), together[bond.A].Y + d * Math.Sin(a));
            apart[bond.B] = (apart[bond.A].X + (d + 120) * Math.Cos(a), apart[bond.A].Y + (d + 120) * Math.Sin(a));
        }
        // Everything as large as fits, its middle in the middle.
        double room = input.Tall ? 860 : 1500, tall = input.Tall ? 820 : 620, cy = input.Tall ? 450 : 330;
        double Side(Func<int, double> low, Func<int, double> high) => Enumerable.Range(0, m.Atoms.Count).Max(high) - Enumerable.Range(0, m.Atoms.Count).Min(low);
        double k0 = Math.Min(1.35, new[] { apart, together }.Min(p => Math.Min(room / Side(i => p[i].X - Radius(i), i => p[i].X + Radius(i)), tall / Side(i => p[i].Y - Radius(i), i => p[i].Y + Radius(i)))));
        double ox = -(Enumerable.Range(0, m.Atoms.Count).Max(i => together[i].X + Radius(i)) + Enumerable.Range(0, m.Atoms.Count).Min(i => together[i].X - Radius(i))) / 2, oy = -(Enumerable.Range(0, m.Atoms.Count).Max(i => together[i].Y + Radius(i)) + Enumerable.Range(0, m.Atoms.Count).Min(i => together[i].Y - Radius(i))) / 2;
        (double X, double Y) On((double X, double Y) p) => (sheet.Width / 2 + (p.X + ox) * k0, cy + (p.Y + oy) * k0);
        var texts = Texts(m);
        var at = Times(c, input, texts.Count, 1.7);
        double dot = Math.Max(17, 21 * Math.Min(1, k0));
        var kinds = m.Atoms.Distinct().ToList();
        int Look(int atom) => kinds.IndexOf(m.Atoms[atom]) is var k && m.Atoms.Count == 2 && kinds.Count == 1 ? atom : kinds.Count == 1 ? atom % 2 : Math.Min(k, 2);
        for (int i = 0; i < m.Atoms.Count; i++)
        {
            var (ax, ay) = On(apart[i]);
            var (tx, ty) = On(together[i]);
            double r = Radius(i) * k0;
            var ring = sheet.Box(ax, ay, r * 2, r * 2, "", "none", "line");
            (ring.Shape, ring.Thick) = ("circle", 3);
            ring.Move(at[1], tx, ty, 1.0);
            // The letter stands clear of the neighbour's shell.
            var near = m.Bonds.Where(b => b.A == i || b.B == i).Select(b => b.A == i ? b.B : b.A).ToList();
            double clear = near.Count == 1 && m.Atoms.Count > 2 ? r * 0.27 : 0, lx = 0, ly = 0;
            if (clear > 0) { double vx = together[i].X - together[near[0]].X, vy = together[i].Y - together[near[0]].Y, vl = Math.Sqrt(vx * vx + vy * vy); (lx, ly) = (vx / vl * clear, vy / vl * clear); }
            sheet.Label(ax + lx, ay + ly, r, m.Atoms[i].Symbol, Math.Min(56, r * 0.52), "ink", font: "semibold").Move(at[1], tx + lx, ty + ly, 1.0);
        }
        double when = at[0];
        double each = Math.Min(0.1, 1.4 / Math.Max(1, m.Atoms.Sum(PeriodicTable.Outer)));
        int extra = m.Extra;
        Figure Put((double X, double Y) a, (double X, double Y) t, int look)
        {
            var (x1, y1) = (a.X, a.Y);
            var e = Electron(sheet, x1, y1, look, dot);
            e.Show(when, "pop", 0.25);
            when += each;
            e.Move(at[1], t.X, t.Y, 1.0);
            return e;
        }
        var sharedOnes = new List<Figure>();
        var alone = new List<Figure>();
        for (int b = 0; b < m.Bonds.Count; b++)
        {
            var bond = m.Bonds[b];
            double a = ways[b] * Math.PI / 180, ux = Math.Cos(a), uy = Math.Sin(a), gap = dot * 1.28;
            var (ca, ta) = (On(apart[bond.A]), On(together[bond.A]));
            var cb = On(apart[bond.B]);
            double ra = Radius(bond.A) * k0, rb = Radius(bond.B) * k0, lens = Lens(bond.Order) * k0;
            var middle = (X: ta.X + ux * (ra - lens / 2), Y: ta.Y + uy * (ra - lens / 2));
            for (int e = 0; e < bond.Order * 2; e++)
            {
                // Two in each row: the first atom's nearer to it, the second's beside it.
                int line = e / 2;
                bool first = e % 2 == 0, fromA = first ? line < bond.FromA : bond.FromA > bond.Order && line >= bond.Order * 2 - bond.FromA;
                double off = (line - (bond.Order - 1) / 2.0) * gap, along = (first ? -1 : 1) * gap * 0.5;
                var target = (middle.X + ux * along - uy * off, middle.Y + uy * along + ux * off);
                int owner = fromA ? bond.A : bond.B, mine = fromA && !first || !fromA && first ? 1 : 0;
                var c0 = fromA ? ca : cb;
                double s = fromA ? 1 : -1, reach = (fromA ? ra : rb) - mine * gap;
                int look = fromA && extra > 0 && bond.A == 0 && m.Bonds.Count == 1 && m.Lone[0] * 2 < extra ? 3 : Look(owner);
                sharedOnes.Add(Put((c0.X + s * ux * reach - uy * off, c0.Y + s * uy * reach + ux * off), target, look));
            }
        }
        for (int i = 0; i < m.Atoms.Count; i++)
        {
            if (m.Lone[i] == 0) continue;
            // The pairs that are not shared stand in the widest gaps between the bonds.
            var taken = m.Bonds.Select((b, k) => b.A == i ? ways[k] : b.B == i ? ways[k] + 180 : double.NaN).Where(v => !double.IsNaN(v)).Select(v => (v % 360 + 360) % 360).OrderBy(v => v).ToList();
            var gaps = taken.Select((v, k) => (From: v, Wide: k + 1 < taken.Count ? taken[k + 1] - v : taken[0] + 360 - v, Pairs: 0)).ToList();
            for (int p = 0; p < m.Lone[i]; p++) { int g = Enumerable.Range(0, gaps.Count).OrderByDescending(q => gaps[q].Wide / (gaps[q].Pairs + 1)).First(); gaps[g] = gaps[g] with { Pairs = gaps[g].Pairs + 1 }; }
            double r = Radius(i) * k0, half = dot * 0.7 / r * 180 / Math.PI;
            foreach (var g in gaps)
                for (int p = 0; p < g.Pairs; p++)
                    foreach (int side in new[] { -1, 1 })
                    {
                        // Where many atoms stand around one, theirs keep to the outside.
                        double middle = around >= 5 && i > 0 ? g.From + 180 + (p - (g.Pairs - 1) / 2.0) * 62 : g.From + g.Wide * (p + 1) / (g.Pairs + 1);
                        double a = (middle + side * half) * Math.PI / 180;
                        var (ca, ta) = (On(apart[i]), On(together[i]));
                        int look = i == 0 && extra > 0 ? 3 : Look(i);
                        if (look == 3) extra--;
                        alone.Add(Put((ca.X + r * Math.Cos(a), ca.Y + r * Math.Sin(a)), (ta.X + r * Math.Cos(a), ta.Y + r * Math.Sin(a)), look));
                    }
        }
        foreach (var e in sharedOnes) e.Pulse(at[2], 1.5);
        int next = 3;
        if (m.Lone.Sum() > 0) { foreach (var e in alone) e.Pulse(at[3], 1.5); next = 4; }
        if (m.Charge != 0)
        {
            double l = Enumerable.Range(0, m.Atoms.Count).Min(i => On(together[i]).X - Radius(i) * k0) - 26, r = Enumerable.Range(0, m.Atoms.Count).Max(i => On(together[i]).X + Radius(i) * k0) + 26;
            double high = Enumerable.Range(0, m.Atoms.Count).Max(i => On(together[i]).Y + Radius(i) * k0) - cy + 10;
            sheet.Path(l, cy, 18, high * 2, "M10,0 L0,0 L0,10 L10,10", 10, 10, "ink", "none", 4).Show(at[next]);
            sheet.Path(r, cy, 18, high * 2, "M0,0 L10,0 L10,10 L0,10", 10, 10, "ink", "none", 4).Show(at[next]);
            sheet.Label(r + 18, cy - high + 16, 90, Charge(m.Charge), 40, "accent", "left", "semibold").Show(at[next] + 0.2, "pop");
        }
        Line(c, sheet, input.Tall ? 960 : 690, at, texts);
        var items = kinds.Select((e, k) => (Math.Min(k, 2), $"electron of {Low(e.Name)}")).ToList();
        if (kinds.Count == 1) items = new() { (0, "electron of one atom"), (1, "electron of the other") };
        if (m.Extra > 0) items.Add((3, "electron from the charge"));
        Legend(sheet, items, input.Tall ? 1070 : 770);
        return new FigurePlan(sheet) { Steps = at, End = at[^1] + 0.9 };
    }
}
