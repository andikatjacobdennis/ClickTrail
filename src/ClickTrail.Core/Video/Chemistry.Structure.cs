using System.Globalization;
using System.Numerics;

namespace ClickTrail.Core.Video;

/// <summary>An atom of a molecule that is drawn. Hydrogens are counted on the atom they belong to, unless they are shown.</summary>
internal sealed class MolAtom
{
    /// <summary>Null for R, the rest of a molecule.</summary>
    public ChemicalElement? Element { get; init; }
    public int Charge { get; set; }
    public int Hydrogens { get; set; }
    public bool Aromatic { get; init; }
    /// <summary>Written in square brackets: its hydrogens and its charge are what is written.</summary>
    public bool Exact { get; init; }
    /// <summary>Its number among the atoms of its element, in the order they are written.</summary>
    public int Number { get; set; }
    /// <summary>Which molecule of the picture it is in.</summary>
    public int Part { get; set; }
    public double X { get; set; }
    public double Y { get; set; }

    public string Symbol => Element?.Symbol ?? "R";
    public string Id => Symbol + Number.ToString(CultureInfo.InvariantCulture);
    public MolAtom Copy() => (MolAtom)MemberwiseClone();
}

/// <param name="Way">1 for a wedge (towards the viewer), −1 for a dashed one (away), from A to B; 0 in the plane.</param>
internal sealed record MolBond(int A, int B, int Order, bool Aromatic = false, int Way = 0)
{
    public bool Has(int atom) => A == atom || B == atom;
    public int Other(int atom) => A == atom ? B : A;
    public bool Is(int a, int b) => A == a && B == b || A == b && B == a;
}

/// <summary>
/// Molecules written on one line: <c>CCO</c> is ethanol, <c>CC(=O)O</c> ethanoic acid, <c>c1ccccc1</c> benzene. Hydrogens are added; branches stand
/// in round brackets, = and # are double and triple bonds, a number closes a ring, small letters are an aromatic ring,
/// <c>[OH-]</c> an atom with its hydrogens and charge, a dot stands between two molecules, ^ is a wedge and _ a dashed bond.
/// </summary>
internal sealed class MolGraph
{
    public List<MolAtom> Atoms { get; } = new();
    public List<MolBond> Bonds { get; } = new();

    public IEnumerable<MolBond> At(int atom) => Bonds.Where(b => b.Has(atom));
    public IEnumerable<int> Next(int atom) => At(atom).Select(b => b.Other(atom));
    public MolBond? Between(int a, int b) => Bonds.FirstOrDefault(x => x.Is(a, b));
    public int BondsOf(int atom) => At(atom).Sum(b => b.Order) + Atoms[atom].Hydrogens;
    /// <summary>Pairs of electrons that are in no bond.</summary>
    public int LonePairs(int atom) => Atoms[atom].Element is not { } e ? 0 : Math.Max(0, ((e.Symbol == "H" ? 1 : PeriodicTable.Outer(e)) - Atoms[atom].Charge - BondsOf(atom)) / 2);

    /// <summary>Names that stand for a molecule or a group.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["water"] = "O", ["ammonia"] = "N", ["methane"] = "C", ["ethane"] = "CC", ["propane"] = "CCC", ["butane"] = "CCCC", ["methylpropane"] = "CC(C)C", ["pentane"] = "CCCCC", ["hexane"] = "CCCCCC",
        ["acetic acid"] = "CC(=O)O", ["formic acid"] = "C(=O)O", ["acetone"] = "CC(=O)C", ["acetylene"] = "C#C", ["ethylene"] = "C=C", ["formaldehyde"] = "C=O", ["acetaldehyde"] = "CC=O", ["aniline"] = "Nc1ccccc1", ["chloroform"] = "ClC(Cl)Cl", ["diethyl ether"] = "CCOCC", ["ethyl acetate"] = "CC(=O)OCC",
        ["ethene"] = "C=C", ["propene"] = "CC=C", ["ethyne"] = "C#C", ["buta-1,3-diene"] = "C=CC=C", ["carbon dioxide"] = "O=C=O", ["hydrogen cyanide"] = "C#N",
        ["methanol"] = "CO", ["ethanol"] = "CCO", ["propan-1-ol"] = "CCCO", ["propan-2-ol"] = "CC(O)C", ["glycerol"] = "OCC(O)CO", ["ethane-1,2-diol"] = "OCCO",
        ["methanal"] = "C=O", ["ethanal"] = "CC=O", ["propanone"] = "CC(=O)C", ["methanoic acid"] = "C(=O)O", ["ethanoic acid"] = "CC(=O)O", ["propanoic acid"] = "CCC(=O)O", ["ethyl ethanoate"] = "CC(=O)OCC",
        ["ethoxyethane"] = "CCOCC", ["methylamine"] = "CN", ["ethylamine"] = "CCN", ["ethanamide"] = "CC(=O)N", ["urea"] = "NC(=O)N", ["glycine"] = "NCC(=O)O", ["alanine"] = "NC(C)C(=O)O", ["lactic acid"] = "CC(O)C(=O)O",
        ["chloromethane"] = "CCl", ["bromoethane"] = "CCBr", ["trichloromethane"] = "ClC(Cl)Cl", ["ethanenitrile"] = "CC#N",
        ["cyclopropane"] = "C1CC1", ["cyclobutane"] = "C1CCC1", ["cyclopentane"] = "C1CCCC1", ["cyclohexane"] = "C1CCCCC1", ["cyclohexene"] = "C1=CCCCC1",
        ["benzene"] = "c1ccccc1", ["methylbenzene"] = "Cc1ccccc1", ["toluene"] = "Cc1ccccc1", ["phenol"] = "Oc1ccccc1", ["phenylamine"] = "Nc1ccccc1", ["benzoic acid"] = "OC(=O)c1ccccc1", ["nitrobenzene"] = "[O-][N+](=O)c1ccccc1",
        ["naphthalene"] = "c1ccc2ccccc2c1", ["pyridine"] = "c1ccncc1", ["acetylsalicylic acid"] = "CC(=O)Oc1ccccc1C(=O)O", ["caffeine"] = "CN1C=NC2=C1C(=O)N(C)C(=O)N2C", ["glucose"] = "OCC1OC(O)C(O)C(O)C1O",
        // Groups, with R for the rest of the molecule.
        ["hydroxyl"] = "RO", ["carboxyl"] = "RC(=O)O", ["amine"] = "RN", ["amino"] = "RN", ["aldehyde"] = "RC=O", ["ketone"] = "RC(=O)R", ["carbonyl"] = "RC(=O)R", ["ester"] = "RC(=O)OR", ["amide"] = "RC(=O)N", ["ether"] = "ROR",
        ["nitrile"] = "RC#N", ["nitro"] = "R[N+](=O)[O-]", ["thiol"] = "RS", ["phenyl"] = "Rc1ccccc1", ["methyl"] = "RC", ["benzene ring"] = "c1ccccc1",
    };

    private static string Low(ChemicalElement e) => e.Name.ToLowerInvariant();

    public static MolGraph Parse(string text)
    {
        string t = text.Trim();
        if (Names.TryGetValue(t, out var known)) t = known;
        if (t.Length == 0) throw new ChemistryException("the structure is empty.");
        if (t.Length > 200) throw new ChemistryException("the structure is longer than 200 letters.");
        ChemistryException Wrong(string why) => new($"\"{text}\": {why}");
        // A word or a formula in its place is met often.
        if (t.Any(char.IsWhiteSpace) || t.Length > 4 && t.All(c => char.IsAsciiLetterLower(c) || c is '-' or ',' || char.IsAsciiDigit(c)) && !t.All(c => "bcnops0123456789-".Contains(c, StringComparison.Ordinal)))
        {
            // Names that begin alike are likely what was meant.
            var near = Names.Keys.Where(n => t.Length >= 4 && n.StartsWith(t[..4], StringComparison.OrdinalIgnoreCase)).Take(6).ToList();
            throw Wrong($"is not a name that is known here ({(near.Count > 0 ? string.Join(", ", near) : "benzene, ethanol, carboxyl …")}): write the molecule on one line, such as CCO for ethanol.");
        }
        var g = new MolGraph();
        var back = new Stack<int>();
        var rings = new Dictionary<int, (int Atom, char Bond, int At)>();
        int prev = -1, part = 0;
        char bond = '\0';
        void Join(int a, int b, char mark, char other = '\0')
        {
            if (mark == '\0') mark = other;
            if (g.Between(a, b) is not null || a == b) throw Wrong($"two atoms are joined twice ({g.Atoms[a].Symbol} and {g.Atoms[b].Symbol}).");
            bool aromatic = mark == ':' || mark == '\0' && g.Atoms[a].Aromatic && g.Atoms[b].Aromatic;
            g.Bonds.Add(new MolBond(a, b, mark switch { '=' => 2, '#' => 3, _ => 1 }, aromatic, mark switch { '^' => 1, '_' => -1, _ => 0 }));
        }
        void Add(MolAtom atom)
        {
            atom.Part = part;
            atom.Number = g.Atoms.Count(a => a.Symbol == atom.Symbol) + 1;
            g.Atoms.Add(atom);
            if (prev >= 0) Join(prev, g.Atoms.Count - 1, bond);
            else if (bond != '\0') throw Wrong($"the bond \"{bond}\" has no atom before it.");
            (prev, bond) = (g.Atoms.Count - 1, '\0');
        }
        for (int i = 0; i < t.Length; i++)
        {
            char ch = t[i];
            string two = i + 1 < t.Length ? t.Substring(i, 2) : "";
            if (two is "Cl" or "Br") { Add(new MolAtom { Element = PeriodicTable.Of(two) }); i++; }
            // "Na" is no nitrogen with something else behind it; "Sc1" is sulphur on a ring.
            else if (two.Length == 2 && char.IsAsciiLetterUpper(ch) && char.IsAsciiLetterLower(two[1]) && !"bcnops".Contains(two[1], StringComparison.Ordinal) && PeriodicTable.Of(two) is { } metal) throw Wrong($"{Low(metal)} is written in square brackets with its charge: [{two}{(metal.Metal ? "+" : "")}].");
            else if (ch is 'B' or 'C' or 'N' or 'O' or 'P' or 'S' or 'F' or 'I') Add(new MolAtom { Element = PeriodicTable.Of(ch.ToString()) });
            else if (ch is 'b' or 'c' or 'n' or 'o' or 'p' or 's') Add(new MolAtom { Element = PeriodicTable.Of(char.ToUpperInvariant(ch).ToString()), Aromatic = true });
            else if (ch == 'R') Add(new MolAtom());
            else if (ch is '-' or '=' or '#' or ':' or '^' or '_') { if (bond != '\0') throw Wrong($"two bonds stand together (\"{bond}{ch}\")."); bond = ch; }
            else if (ch == '(') { if (prev < 0) throw Wrong("a branch in round brackets comes after an atom."); back.Push(prev); }
            else if (ch == ')') { if (back.Count == 0) throw Wrong("a bracket is closed that was not opened."); if (bond != '\0') throw Wrong("a bond stands at the end of a branch."); prev = back.Pop(); }
            else if (ch == '.') { if (prev < 0 || bond != '\0') throw Wrong("a dot stands between two molecules."); if (back.Count > 0) throw Wrong("a branch is not closed before the dot."); (prev, bond) = (-1, '\0'); part++; }
            else if (char.IsAsciiDigit(ch) || ch == '%')
            {
                int n = ch - '0';
                if (ch == '%') { if (i + 2 >= t.Length || !int.TryParse(t.AsSpan(i + 1, 2), NumberStyles.None, CultureInfo.InvariantCulture, out n)) throw Wrong("% is followed by the two figures of a ring."); i += 2; }
                if (prev < 0) throw Wrong("a ring's number comes after an atom.");
                if (ch != '%' && !rings.ContainsKey(n) && !t[(i + 1)..].Contains(ch)) throw Wrong($"the number {ch} opens a ring that is not closed: a molecule is written with its atoms one after the other (CCO is ethanol), without how many there are.");
                if (rings.Remove(n, out var open)) { Join(open.Atom, prev, bond, open.Bond); }
                else rings[n] = (prev, bond, i);
                bond = '\0';
            }
            else if (ch == '[')
            {
                int end = t.IndexOf(']', i);
                if (end < 0) throw Wrong("a square bracket is not closed.");
                string inside = t[(i + 1)..end];
                var m = System.Text.RegularExpressions.Regex.Match(inside, @"^(?<s>[A-Z][a-z]?|[bcnops])(?:H(?<h>\d?))?(?<q>[+-]+\d?|\d[+-])?$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
                if (!m.Success && System.Text.RegularExpressions.Regex.Match(inside, @"^H(?<q>[+-])?$", System.Text.RegularExpressions.RegexOptions.CultureInvariant) is { Success: true } h) m = h;
                string symbol = m.Groups["s"].Success ? m.Groups["s"].Value : "H";
                bool small = symbol.Length == 1 && char.IsAsciiLetterLower(symbol[0]);
                if (!m.Success || PeriodicTable.Of(small ? symbol.ToUpperInvariant() : symbol) is not { } e) throw Wrong($"\"[{inside}]\" is not an atom: write its element, its hydrogens and its charge, such as [OH-], [NH4+] or [H].");
                string q = m.Groups["q"].Value;
                int size = q.Length == 0 ? 0 : q.Any(char.IsAsciiDigit) ? q.First(char.IsAsciiDigit) - '0' : q.Length;
                bool hydrogens = m.Groups["h"].Success;
                Add(new MolAtom { Element = e, Aromatic = small, Exact = true, Charge = q.Contains('-', StringComparison.Ordinal) ? -size : size, Hydrogens = hydrogens ? m.Groups["h"].Value.Length == 0 ? 1 : m.Groups["h"].Value[0] - '0' : 0 });
                i = end;
            }
            else if (ch == 'H') throw Wrong("hydrogens are added by themselves: write the other atoms only (O is water, C methane, CCO ethanol), or [H] for one that is shown on its own.");
            else if (PeriodicTable.Of(two) is { } e2 || PeriodicTable.Of(ch.ToString()) is { } e1 && (e2 = e1) is not null) throw Wrong($"{Low(e2)} is written in square brackets with its charge: [{e2.Symbol}+].");
            else throw Wrong($"\"{ch}\" does not belong in a molecule on one line: atoms (C, N, O, Cl), =, #, round brackets for branches and numbers for rings.");
        }
        if (back.Count > 0) throw Wrong("a branch is not closed.");
        if (rings.Count > 0) throw Wrong($"the ring {rings.Keys.First()} is not closed: write its number after the atom that closes it too.");
        if (bond != '\0') throw Wrong("a bond stands at the end.");
        if (prev < 0) throw Wrong("a dot stands between two molecules.");
        if (g.Atoms.Count > 60) throw Wrong("more than 60 atoms do not fit in one picture.");
        g.AddHydrogens(Wrong);
        g.Alternate(Wrong);
        foreach (int i in Enumerable.Range(0, g.Atoms.Count)) if (g.TooMany(i) is { } many) throw Wrong(many);
        return g;
    }

    public static string? Problem(string? text)
    {
        try { Parse(text ?? ""); return null; }
        catch (ChemistryException ex) { return ex.Message; }
    }

    private static readonly Dictionary<string, int[]> Makes = new(StringComparer.Ordinal)
    {
        ["B"] = new[] { 3 }, ["C"] = new[] { 4 }, ["N"] = new[] { 3 }, ["O"] = new[] { 2 }, ["P"] = new[] { 3, 5 }, ["S"] = new[] { 2, 4, 6 }, ["F"] = new[] { 1 }, ["Cl"] = new[] { 1 }, ["Br"] = new[] { 1 }, ["I"] = new[] { 1 }, ["R"] = new[] { 1 },
    };

    private void AddHydrogens(Func<string, ChemistryException> wrong)
    {
        for (int i = 0; i < Atoms.Count; i++)
        {
            var a = Atoms[i];
            if (a.Exact) continue;
            // An atom of an aromatic ring shares one more electron with the ring, but for O and S, and N with three neighbours.
            int sum = At(i).Sum(b => b.Order) + (a.Aromatic && (a.Symbol is "C" or "B" || a.Symbol is "N" or "P" && At(i).Count() < 3) && At(i).All(b => b.Order == 1) ? 1 : 0);
            var makes = Makes[a.Symbol];
            int whole = makes.FirstOrDefault(m => m >= sum);
            if (whole == 0) throw wrong($"{a.Id} has {ChemText.Count(sum, "bond")}: {(a.Element is null ? "R" : Low(a.Element))} makes {makes[^1]}{(a.Symbol == "N" ? " (with four it has a charge: [N+])" : "")}.");
            a.Hydrogens = a.Element is null ? 0 : whole - sum;
        }
    }

    /// <summary>What is wrong when an atom has more bonds than its electrons allow; null when it does not.</summary>
    public string? TooMany(int i)
    {
        var a = Atoms[i];
        if (a.Element is not { } e) return null;
        int bonds = BondsOf(i), has = (e.Symbol == "H" ? 1 : PeriodicTable.Outer(e)) - a.Charge;
        int most = e.Symbol == "H" ? Math.Min(1, has < 0 ? 0 : 1) - (a.Charge != 0 ? 1 : 0) : e.Metal ? 0 : has < 4 ? has : e.Period >= 3 ? has : 8 - has;
        return bonds <= Math.Max(0, most) ? null : $"{a.Id} has {ChemText.Count(bonds, "bond")}{(a.Charge != 0 ? $" and a charge of {(a.Charge > 0 ? "+" : "−")}{Math.Abs(a.Charge)}" : "")}: {Low(e)} can have {Math.Max(0, most)} then.";
    }

    /// <summary>Gives aromatic rings their double bonds, one for every second bond.</summary>
    private void Alternate(Func<string, ChemistryException> wrong)
    {
        if (!Bonds.Any(b => b.Aromatic)) return;
        var needs = Enumerable.Range(0, Atoms.Count).Where(i => Atoms[i].Aromatic && Atoms[i].Element is not null && At(i).All(b => b.Order == 1)
            && (Atoms[i].Symbol is "C" or "B" ? At(i).Count() + Atoms[i].Hydrogens < 4 : Atoms[i].Symbol is "N" or "P" && At(i).Count() + Atoms[i].Hydrogens < 3 + Atoms[i].Charge)).ToHashSet();
        var chosen = new HashSet<int>();
        bool Try(List<int> left)
        {
            if (left.Count == 0) return true;
            int at = left[0];
            for (int b = 0; b < Bonds.Count; b++)
            {
                if (!Bonds[b].Aromatic || !Bonds[b].Has(at)) continue;
                int other = Bonds[b].Other(at);
                if (!left.Contains(other)) continue;
                chosen.Add(b);
                if (Try(left.Where(x => x != at && x != other).ToList())) return true;
                chosen.Remove(b);
            }
            return false;
        }
        if (!Try(needs.ToList())) throw wrong("the small letters do not make an aromatic ring: its double bonds cannot stand at every second bond. Write [nH] for a nitrogen with a hydrogen.");
        foreach (int b in chosen) Bonds[b] = Bonds[b] with { Order = 2 };
    }

    /// <summary>Its formula: carbon and hydrogen first, then the others by letter; without carbon as it is usually written (NH3, H2SO4, OH^-).</summary>
    public string Formula(int? part = null)
    {
        var count = new SortedDictionary<string, int>(StringComparer.Ordinal);
        void Add(string s, int n) { if (n > 0) count[s] = count.GetValueOrDefault(s) + n; }
        var own = Atoms.Where(a => part is null || a.Part == part).ToList();
        foreach (var a in own) { Add(a.Symbol, 1); Add("H", a.Hydrogens); }
        int charge = own.Sum(a => a.Charge);
        bool carbon = count.ContainsKey("C"), last = !carbon && (count.Keys.All(k => k is "H" or "N" or "P" or "B" or "Si" or "As") || charge == -1 && count.Count == 2 && count.GetValueOrDefault("O") == 1);
        var order = count.Keys.OrderBy(k => carbon ? k == "C" ? 0 : k == "H" ? 1 : 2 : k == "H" ? last ? 9 : 0 : k == "O" ? 2 : 1).ThenBy(k => k, StringComparer.Ordinal);
        // Two that everybody writes with their hydrogen first.
        if (carbon && count.Count == 3 && count["C"] == 1 && count.GetValueOrDefault("H") == 1 && (count.GetValueOrDefault("N") == 1 && charge == 0 || count.GetValueOrDefault("O") == 3 && charge == -1)) order = count.Keys.OrderBy(k => k == "H" ? 0 : k == "C" ? 1 : 2);
        return string.Concat(order.Select(k => k + (count[k] > 1 ? count[k].ToString(CultureInfo.InvariantCulture) : ""))) + (charge == 0 ? "" : $"^{(Math.Abs(charge) > 1 ? Math.Abs(charge) : "")}{(charge > 0 ? "+" : "-")}");
    }

    /// <summary>The same molecule with every hydrogen an atom of its own.</summary>
    public MolGraph WithHydrogens()
    {
        var g = new MolGraph();
        foreach (var a in Atoms) g.Atoms.Add(a.Copy());
        g.Bonds.AddRange(Bonds);
        for (int i = 0, n = Atoms.Count; i < n; i++)
        {
            // A lone atom keeps its hydrogens in its name when it is an ion that is written so.
            for (int h = 0; h < Atoms[i].Hydrogens; h++)
            {
                g.Atoms.Add(new MolAtom { Element = PeriodicTable.Of("H"), Exact = true, Part = Atoms[i].Part, Number = g.Atoms.Count(a => a.Symbol == "H") + 1 });
                g.Bonds.Add(new MolBond(i, g.Atoms.Count - 1, 1));
            }
            g.Atoms[i].Hydrogens = 0;
        }
        return g;
    }

    // ------------------------------------------------------------------------------------------------ rings

    /// <summary>The smallest rings, each as its atoms in order.</summary>
    public IReadOnlyList<IReadOnlyList<int>> Rings()
    {
        int parts = Atoms.Select(a => a.Part).Distinct().Count(), wanted = Bonds.Count - Atoms.Count + parts;
        if (wanted <= 0) return Array.Empty<IReadOnlyList<int>>();
        var found = new List<(IReadOnlyList<int> Atoms, BigInteger Bonds)>();
        for (int b = 0; b < Bonds.Count; b++)
        {
            // The shortest way round from one end of the bond to the other.
            var from = new Dictionary<int, int> { [Bonds[b].A] = -1 };
            var queue = new Queue<int>(new[] { Bonds[b].A });
            while (queue.Count > 0 && !from.ContainsKey(Bonds[b].B))
            {
                int at = queue.Dequeue();
                for (int k = 0; k < Bonds.Count; k++)
                {
                    if (k == b || !Bonds[k].Has(at)) continue;
                    int to = Bonds[k].Other(at);
                    if (from.TryAdd(to, at)) queue.Enqueue(to);
                }
            }
            if (!from.ContainsKey(Bonds[b].B)) continue;
            var ring = new List<int>();
            for (int at = Bonds[b].B; at >= 0; at = from[at]) ring.Add(at);
            var bits = BigInteger.Zero;
            for (int k = 0; k < ring.Count; k++) bits |= BigInteger.One << Bonds.FindIndex(x => x.Is(ring[k], ring[(k + 1) % ring.Count]));
            if (!found.Any(f => f.Bonds == bits)) found.Add((ring, bits));
        }
        var kept = new List<IReadOnlyList<int>>();
        var basis = new List<BigInteger>();
        foreach (var (ring, bits) in found.OrderBy(f => f.Atoms.Count))
        {
            var left = bits;
            foreach (var v in basis) if ((left ^ v) < left) left ^= v;
            if (left.IsZero) continue;
            basis.Add(left);
            basis.Sort((x, y) => y.CompareTo(x));
            kept.Add(ring);
            if (kept.Count == wanted) break;
        }
        return kept;
    }

    // ------------------------------------------------------------------------------------------------ groups

    /// <summary>What a group of a molecule is called, how it is written, and what molecules with it are.</summary>
    internal sealed record Group(string Name, string Written, string Kind);

    internal static readonly IReadOnlyList<Group> Groups = new Group[]
    {
        new("benzene ring", "C~6~H~6~, with one H less for each neighbour", "arenes"), new("carboxyl", "–COOH", "carboxylic acids"), new("ester", "–COO–", "esters"), new("amide", "–CO–N", "amides"), new("nitro", "–NO~2~", "nitro compounds"),
        new("nitrile", "–C≡N", "nitriles"), new("aldehyde", "–CHO", "aldehydes"), new("ketone", "C=O between two carbons", "ketones"), new("hydroxyl", "–OH", "alcohols"), new("amine", "–NH~2~", "amines"), new("ether", "C–O–C", "ethers"),
        new("thiol", "–SH", "thiols"), new("halogen", "", "halogen compounds"), new("alkene", "C=C", "alkenes"), new("alkyne", "C≡C", "alkynes"), new("methyl", "–CH~3~", ""),
    };

    private static readonly Dictionary<string, string> Other = new(StringComparer.Ordinal)
    {
        ["benzene"] = "benzene ring", ["phenyl"] = "benzene ring", ["ring"] = "benzene ring", ["alcohol"] = "hydroxyl", ["acid"] = "carboxyl", ["carboxylic acid"] = "carboxyl", ["amino"] = "amine", ["carbonyl"] = "ketone", ["double bond"] = "alkene", ["triple bond"] = "alkyne",
    };

    internal static string? GroupName(string text)
    {
        string t = text.Trim().ToLowerInvariant();
        if (t.EndsWith(" group", StringComparison.Ordinal)) t = t[..^6];
        t = Other.GetValueOrDefault(t, t);
        return Groups.Any(g => g.Name == t) ? t : null;
    }

    /// <summary>The groups it has, each with its atoms; an atom that is part of a larger group is not told again as a smaller one.</summary>
    public IReadOnlyList<(string Name, IReadOnlyList<int> Atoms)> Found()
    {
        var made = new List<(string, IReadOnlyList<int>)>();
        var used = new HashSet<int>();
        void Take(string name, params int[] atoms) { made.Add((name, atoms)); foreach (int a in atoms) if (Atoms[a].Symbol != "C") used.Add(a); }
        bool C(int i) => Atoms[i].Symbol is "C" or "R";
        int H(int i) => Atoms[i].Hydrogens + Next(i).Count(n => Atoms[n].Symbol == "H");
        List<int> Heavy(int i) => Next(i).Where(n => Atoms[n].Symbol != "H").ToList();
        foreach (var ring in Rings())
            if (ring.Count == 6 && ring.All(i => Atoms[i].Symbol == "C") && Enumerable.Range(0, 6).Count(k => Between(ring[k], ring[(k + 1) % 6])!.Order == 2) == 3) Take("benzene ring", ring.ToArray());
        var rings = made.SelectMany(m => m.Item2).ToHashSet();
        for (int i = 0; i < Atoms.Count; i++)
        {
            if (Atoms[i].Symbol != "C") continue;
            var o = At(i).Where(b => b.Order == 2 && Atoms[b.Other(i)].Symbol == "O").Select(b => b.Other(i)).ToList();
            if (o.Count != 1) continue;
            var single = At(i).Where(b => b.Order == 1 && Atoms[b.Other(i)].Symbol is "O" or "N").Select(b => b.Other(i)).ToList();
            int? acid = single.Cast<int?>().FirstOrDefault(s => Atoms[s!.Value].Symbol == "O" && (H(s.Value) > 0 || Atoms[s.Value].Charge < 0)), ester = single.Cast<int?>().FirstOrDefault(s => Atoms[s!.Value].Symbol == "O" && Heavy(s.Value).Count == 2), amide = single.Cast<int?>().FirstOrDefault(s => Atoms[s!.Value].Symbol == "N");
            if (acid is { } x) Take("carboxyl", i, o[0], x);
            else if (ester is { } y) Take("ester", i, o[0], y);
            else if (amide is not null) Take("amide", single.Where(s => Atoms[s].Symbol == "N").Prepend(o[0]).Prepend(i).ToArray());
            else if (H(i) > 0) Take("aldehyde", i, o[0]);
            else if (Heavy(i).Count == 3) Take("ketone", i, o[0]);
        }
        for (int i = 0; i < Atoms.Count; i++)
        {
            if (used.Contains(i)) continue;
            var heavy = Heavy(i);
            switch (Atoms[i].Symbol)
            {
                case "N" when At(i).Any(b => b.Order == 3 && C(b.Other(i))): Take("nitrile", i, At(i).First(b => b.Order == 3).Other(i)); break;
                case "N" when heavy.Count(n => Atoms[n].Symbol == "O") == 2: Take("nitro", heavy.Where(n => Atoms[n].Symbol == "O").Prepend(i).ToArray()); break;
                case "O" when H(i) > 0 && heavy.Count == 1 && C(heavy[0]): Take("hydroxyl", i); break;
                case "O" when heavy.Count == 2 && heavy.All(C) && !Atoms[i].Aromatic: Take("ether", i, heavy[0], heavy[1]); break;
                case "N" when heavy.Count >= 1 && heavy.All(C) && At(i).All(b => b.Order == 1) && !Atoms[i].Aromatic: Take("amine", i); break;
                case "S" when H(i) > 0 && heavy.Count == 1: Take("thiol", i); break;
                case "F" or "Cl" or "Br" or "I" when heavy.Count == 1: Take("halogen", i); break;
            }
        }
        foreach (var b in Bonds)
            if (Atoms[b.A].Symbol == "C" && Atoms[b.B].Symbol == "C" && !(rings.Contains(b.A) && rings.Contains(b.B)) && !b.Aromatic && b.Order > 1) made.Add((b.Order == 2 ? "alkene" : "alkyne", new[] { b.A, b.B }));
        for (int i = 0; i < Atoms.Count; i++) if (Atoms[i].Symbol == "C" && H(i) == 3 && Heavy(i).Count == 1) made.Add(("methyl", new[] { i }));
        return made.OrderBy(m => Groups.Select((g, k) => (g, k)).First(x => x.g.Name == m.Item1).k).ToList();
    }

    // ------------------------------------------------------------------------------------------------ electrons that move

    /// <summary>A curly arrow: two electrons from an atom (its lone pair) or a bond, to an atom or a bond.</summary>
    internal sealed record Move(int FromA, int? FromB, int ToA, int? ToB, bool NewBond);

    /// <summary>An atom by its name: "O1", or "O" when there is one.</summary>
    public int Atom(string id, string whole)
    {
        id = id.Trim();
        int at = Atoms.FindIndex(a => a.Id == id);
        if (at >= 0) return at;
        var same = Atoms.Where(a => a.Symbol == id).ToList();
        if (same.Count == 1) return Atoms.IndexOf(same[0]);
        if (same.Count > 1) throw new ChemistryException($"\"{whole}\": there are {same.Count} atoms {id}: write which one, {same[0].Id} to {same[^1].Id}, in the order they are written.");
        throw new ChemistryException($"\"{whole}\": there is no atom {id}; it has {string.Join(", ", Atoms.Select(a => a.Id).Take(12))}{(Atoms.Count > 12 ? " …" : "")}.{(id.StartsWith('H') ? " A hydrogen that an arrow needs is written as an atom of its own: [H]Br." : "")}");
    }

    private (int A, int? B) Place(string text, string whole)
    {
        var ends = text.Trim().Split(new[] { '-', '=', '#' }, StringSplitOptions.TrimEntries);
        if (ends.Length is < 1 or > 2 || ends.Any(e => e.Length == 0)) throw new ChemistryException($"\"{whole}\": an arrow is written from an atom or a bond to an atom or a bond: \"O1 -> C1\", \"C1-Br1 -> Br1\".");
        int a = Atom(ends[0], whole);
        return (a, ends.Length == 2 ? Atom(ends[1], whole) : null);
    }

    public Move Arrow(string text)
    {
        var sides = text.Split(new[] { "->", "→" }, StringSplitOptions.None);
        if (sides.Length != 2) throw new ChemistryException($"\"{text}\": an arrow is written with where the electrons are and where they go: \"O1 -> C1\".");
        var (a, b) = Place(sides[0], text);
        var (c, d) = Place(sides[1], text);
        if (b is { } b1 && Between(a, b1) is null) throw new ChemistryException($"\"{text}\": {Atoms[a].Id} and {Atoms[b1].Id} have no bond between them.");
        if (b is null && LonePairs(a) == 0) throw new ChemistryException($"\"{text}\": {Atoms[a].Id} has no lone pair to give: an arrow starts at a lone pair or at a bond ({Atoms[a].Id}-…).");
        if (b is null)
        {
            // To an atom: a new bond with it; to a bond of its own: one more there.
            if (d is { } d1 && c != a && d1 != a) throw new ChemistryException($"\"{text}\": a lone pair of {Atoms[a].Id} makes a bond of {Atoms[a].Id}: write the atom it goes to.");
            int to = d is { } d2 ? c == a ? d2 : c : c;
            if (to == a) throw new ChemistryException($"\"{text}\": the arrow goes to the atom it starts from.");
            return new Move(a, null, a, to, true);
        }
        if (d is null)
        {
            if (c == a || c == b) return new Move(a, b, c, null, false);
            throw new ChemistryException($"\"{text}\": the electrons of a bond go to one of its two atoms, or make a new bond: write the bond, {Atoms[a].Id}-{Atoms[c].Id} or {Atoms[b.Value].Id}-{Atoms[c].Id}.");
        }
        if (c != a && c != b && d != a && d != b) throw new ChemistryException($"\"{text}\": the new bond has to be one of {Atoms[a].Id} or {Atoms[b.Value].Id}.");
        // The atom that keeps its share comes first.
        return c == a || c == b ? new Move(a, b, c, d, true) : new Move(a, b, d.Value, c, true);
    }

    /// <summary>The molecules after the arrows: bonds and charges as the electrons leave them.</summary>
    public MolGraph After(IReadOnlyList<Move> moves)
    {
        var g = new MolGraph();
        foreach (var a in Atoms) g.Atoms.Add(a.Copy());
        g.Bonds.AddRange(Bonds.Select(b => b with { Aromatic = false }));
        void Change(int a, int b, int by)
        {
            int at = g.Bonds.FindIndex(x => x.Is(a, b));
            if (at < 0) { g.Bonds.Add(new MolBond(a, b, by)); return; }
            int now = g.Bonds[at].Order + by;
            if (now <= 0) g.Bonds.RemoveAt(at); else g.Bonds[at] = g.Bonds[at] with { Order = now };
        }
        foreach (var m in moves)
        {
            // A pair in a bond counts one electron for each of its atoms, a lone pair two for its own.
            if (m.FromB is { } b) { Change(m.FromA, b, -1); g.Atoms[m.FromA].Charge++; g.Atoms[b].Charge++; }
            else g.Atoms[m.FromA].Charge += 2;
            if (m.ToB is { } d) { Change(m.ToA, d, 1); g.Atoms[m.ToA].Charge--; g.Atoms[d].Charge--; }
            else g.Atoms[m.ToA].Charge -= 2;
        }
        // Which atoms hang together now.
        var part = Enumerable.Repeat(-1, g.Atoms.Count).ToArray();
        int parts = 0;
        for (int i = 0; i < part.Length; i++)
        {
            if (part[i] >= 0) continue;
            var queue = new Queue<int>(new[] { i });
            part[i] = parts;
            while (queue.Count > 0) foreach (int n in g.Next(queue.Dequeue())) if (part[n] < 0) { part[n] = parts; queue.Enqueue(n); }
            parts++;
        }
        for (int i = 0; i < part.Length; i++) g.Atoms[i].Part = part[i];
        for (int i = 0; i < g.Atoms.Count; i++)
            if (g.TooMany(i) is { } many) throw new ChemistryException($"after these arrows {many} Move the electrons of one of its bonds away in the same step.");
        return g;
    }
}
