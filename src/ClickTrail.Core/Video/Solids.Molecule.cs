using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>A molecule: a known one by its name, or one from its atoms and bonds.</summary>
public sealed class SolidMolecule
{
    /// <summary>"water", "methane", "benzene", or a formula: "H2O".</summary>
    public string? Of { get; set; }
    /// <summary>Its atoms: ["C1", "C2", "O", "H1", "H2"]; a number tells those of one kind apart.</summary>
    public List<string> Atoms { get; set; } = new();
    /// <summary>Its bonds: ["C1-C2", "C2=O", "N1#N2"].</summary>
    public List<string> Bonds { get; set; } = new();
    /// <summary>Where the atoms are, in the same order, in ångström; without it, the places are worked out.</summary>
    public List<List<double>> At { get; set; } = new();
    /// <summary>"sticks": balls and sticks (the usual); "filled": as large as the atoms are.</summary>
    public string? Style { get; set; }
    /// <summary>The letters of the elements on the balls.</summary>
    public bool? Letters { get; set; }
    /// <summary>Under it: which colour is which element.</summary>
    public bool? Legend { get; set; }
    /// <summary>What is written over it; without it, the formula of a known one.</summary>
    public string? Label { get; set; }
    /// <summary>How fast it turns, in degrees a second (11); 0: it stands still.</summary>
    public double? Spin { get; set; }
}

/// <summary>What is known of an element.</summary>
/// <param name="Bond">Half the length of a bond between two of it, in ångström.</param>
/// <param name="Big">How large the atom is from outside, in ångström.</param>
/// <param name="Outer">Its outer electrons; 0 where they do not tell the shape.</param>
internal sealed record SolidElement(string Symbol, string Name, int Number, string Color, double Bond, double Big, int Outer)
{
    /// <summary>The colours are the usual ones of chemistry, a little calmer.</summary>
    public static readonly IReadOnlyList<SolidElement> All = new SolidElement[]
    {
        new("H", "hydrogen", 1, "#F1F4F8", 0.31, 1.10, 1), new("He", "helium", 2, "#CDEFF2", 0.28, 1.40, 2), new("Li", "lithium", 3, "#B78BE6", 1.28, 1.82, 1), new("Be", "beryllium", 4, "#B9DB4B", 0.96, 1.53, 2),
        new("B", "boron", 5, "#F0AFA6", 0.84, 1.92, 3), new("C", "carbon", 6, "#454D59", 0.76, 1.70, 4), new("N", "nitrogen", 7, "#3E63D8", 0.71, 1.55, 5), new("O", "oxygen", 8, "#E0372E", 0.66, 1.52, 6),
        new("F", "fluorine", 9, "#8FD46A", 0.57, 1.47, 7), new("Ne", "neon", 10, "#A9DDEB", 0.58, 1.54, 8), new("Na", "sodium", 11, "#A35CE0", 1.66, 2.27, 1), new("Mg", "magnesium", 12, "#7FCB3F", 1.41, 1.73, 2),
        new("Al", "aluminium", 13, "#BFA6A6", 1.21, 1.84, 3), new("Si", "silicon", 14, "#E3C08E", 1.11, 2.10, 4), new("P", "phosphorus", 15, "#F08A24", 1.07, 1.80, 5), new("S", "sulfur", 16, "#F0CC38", 1.05, 1.80, 6),
        new("Cl", "chlorine", 17, "#3FBF4A", 1.02, 1.75, 7), new("Ar", "argon", 18, "#8AD0DD", 1.06, 1.88, 8), new("K", "potassium", 19, "#8B48C9", 2.03, 2.75, 1), new("Ca", "calcium", 20, "#63C23A", 1.76, 2.31, 2),
        new("Fe", "iron", 26, "#D9692F", 1.32, 2.04, 0), new("Cu", "copper", 29, "#C67B3A", 1.32, 1.96, 0), new("Zn", "zinc", 30, "#8287B3", 1.22, 2.01, 0), new("Br", "bromine", 35, "#A03A2E", 1.20, 1.85, 7),
        new("Ag", "silver", 47, "#C3C9D1", 1.45, 2.11, 0), new("I", "iodine", 53, "#8C2C97", 1.39, 1.98, 7), new("Xe", "xenon", 54, "#5FA6B8", 1.40, 2.16, 8), new("Au", "gold", 79, "#E3B93C", 1.36, 2.14, 0), new("Pb", "lead", 82, "#5B616B", 1.46, 2.02, 4),
    };

    public static SolidElement? Of(string name)
    {
        string letters = new(name.TakeWhile(char.IsAsciiLetter).ToArray());
        return All.FirstOrDefault(e => e.Symbol == letters);
    }
}

/// <summary>The atoms of a molecule, what holds them together, and where they are.</summary>
internal sealed partial class SolidStructure
{
    public List<(string Name, SolidElement Element)> Atoms { get; } = new();
    public List<(int A, int B, int Order)> Bonds { get; } = new();
    public V3[] Places { get; private set; } = Array.Empty<V3>();
    public string? Name { get; private init; }
    public string Formula { get; private set; } = "";

    // Name | formula | atoms | bonds | measured lengths in ångström | measured angles in degrees | turns about a bond.
    private static readonly string[] Known =
    {
        "water|H₂O|O H1 H2|O-H1 O-H2|O-H 0.958|H-O-H 104.5",
        "carbon dioxide|CO₂|C O1 O2|C=O1 C=O2|C=O 1.163|O-C-O 180",
        "carbon monoxide|CO|C O|C#O|C#O 1.128",
        "methane|CH₄|C H1 H2 H3 H4|C-H1 C-H2 C-H3 C-H4|C-H 1.087",
        "ammonia|NH₃|N H1 H2 H3|N-H1 N-H2 N-H3|N-H 1.012|H-N-H 106.7",
        "ethanol|C₂H₅OH|C1 C2 O H1 H2 H3 H4 H5 H6|C1-C2 C2-O C1-H1 C1-H2 C1-H3 C2-H4 C2-H5 O-H6|C-C 1.512 C-O 1.431 O-H 0.971 C-H 1.095|C-C-O 107.8 C-O-H 105.4",
        "methanol|CH₃OH|C O H1 H2 H3 H4|C-O C-H1 C-H2 C-H3 O-H4|C-O 1.425 O-H 0.945 C-H 1.094|C-O-H 108.5",
        "benzene|C₆H₆|C1 C2 C3 C4 C5 C6 H1 H2 H3 H4 H5 H6|C1=C2 C2-C3 C3=C4 C4-C5 C5=C6 C6-C1 C1-H1 C2-H2 C3-H3 C4-H4 C5-H5 C6-H6|C-C 1.39 C=C 1.39 C-H 1.084|C-C-C 120 C-C-H 120",
        "ethane|C₂H₆|C1 C2 H1 H2 H3 H4 H5 H6|C1-C2 C1-H1 C1-H2 C1-H3 C2-H4 C2-H5 C2-H6|C-C 1.535 C-H 1.094|C-C-H 111.2",
        "ethene|C₂H₄|C1 C2 H1 H2 H3 H4|C1=C2 C1-H1 C1-H2 C2-H3 C2-H4|C=C 1.339 C-H 1.087|H-C-H 117.4 C-C-H 121.3",
        "ethyne|C₂H₂|C1 C2 H1 H2|C1#C2 C1-H1 C2-H2|C#C 1.203 C-H 1.063",
        "hydrogen|H₂|H1 H2|H1-H2|H-H 0.741", "oxygen|O₂|O1 O2|O1=O2|O=O 1.208", "nitrogen|N₂|N1 N2|N1#N2|N#N 1.098", "chlorine|Cl₂|Cl1 Cl2|Cl1-Cl2|Cl-Cl 1.988",
        "ozone|O₃|O1 O2 O3|O1=O2 O1-O3|O=O 1.278 O-O 1.278|O-O-O 116.8",
        "hydrogen chloride|HCl|H Cl|H-Cl|H-Cl 1.275", "hydrogen fluoride|HF|H F|H-F|H-F 0.917",
        "hydrogen sulfide|H₂S|S H1 H2|S-H1 S-H2|S-H 1.336|H-S-H 92.1",
        "sulfur dioxide|SO₂|S O1 O2|S=O1 S=O2|S=O 1.431|O-S-O 119.3",
        "hydrogen peroxide|H₂O₂|O1 O2 H1 H2|O1-O2 O1-H1 O2-H2|O-O 1.475 O-H 0.95|O-O-H 94.8|H1-O1-O2-H2 119.8",
        "boron trifluoride|BF₃|B F1 F2 F3|B-F1 B-F2 B-F3|B-F 1.307|F-B-F 120",
        "phosphorus pentachloride|PCl₅|P Cl1 Cl2 Cl3 Cl4 Cl5|P-Cl1 P-Cl2 P-Cl3 P-Cl4 P-Cl5|P-Cl1 2.14 P-Cl2 2.14 P-Cl 2.02",
        "sulfur hexafluoride|SF₆|S F1 F2 F3 F4 F5 F6|S-F1 S-F2 S-F3 S-F4 S-F5 S-F6|S-F 1.561",
        "chloromethane|CH₃Cl|C Cl H1 H2 H3|C-Cl C-H1 C-H2 C-H3|C-Cl 1.785 C-H 1.09|H-C-H 110",
        "methanal|CH₂O|C O H1 H2|C=O C-H1 C-H2|C=O 1.205 C-H 1.111|H-C-H 116.5 O-C-H 121.75",
    };

    public static IReadOnlyList<string> Names { get; } = Known.Select(k => k.Split('|')[0]).ToList();

    [GeneratedRegex(@"^\s*([A-Z][a-z]?\w*)\s*([-–=#≡])\s*([A-Z][a-z]?\w*)\s*$")] private static partial Regex Bond();

    private static string Plain(string formula) => new(formula.Trim().Select(c => c is >= '₀' and <= '₉' ? (char)('0' + (c - '₀')) : c).ToArray());

    /// <summary>The structure of what is written; null (and what is wrong) when it is none.</summary>
    public static SolidStructure? Of(SolidMolecule m, List<string> wrong)
    {
        string[]? data = null;
        if (m.Atoms.Count == 0)
        {
            if (string.IsNullOrWhiteSpace(m.Of)) { wrong.Add("\"molecule\" needs \"of\" (a name: \"water\") or its \"atoms\" and \"bonds\"."); return null; }
            string wanted = Plain(m.Of);
            data = Known.Select(k => k.Split('|')).FirstOrDefault(k => k[0].Equals(wanted, StringComparison.OrdinalIgnoreCase) || Plain(k[1]) == wanted);
            if (data is null) { wrong.Add($"\"{m.Of}\" is not known{(UnknownNames.Nearest(m.Of, Names) is { } near ? $" (did you mean \"{near}\"?)" : "")}: give its \"atoms\" ([\"O\", \"H1\", \"H2\"]) and \"bonds\" ([\"O-H1\", \"O-H2\"]), or use one of these: {string.Join(", ", Names)}."); return null; }
        }
        var atoms = data?[2].Split(' ') ?? m.Atoms.Select(a => a.Trim()).ToArray();
        var bonds = data?[3].Split(' ') ?? m.Bonds.ToArray();
        var made = new SolidStructure { Name = data?[0] };
        if (atoms.Length > 80) { wrong.Add("a molecule has at most 80 atoms here."); return null; }
        foreach (var a in atoms)
        {
            if (SolidElement.Of(a) is not { } e) { wrong.Add($"\"{a}\" is no atom: write the element's letters, and a number to tell them apart: \"C1\", \"H2\", \"Cl\"."); return null; }
            // Several of one kind without numbers get them in turn.
            string name = a;
            if (atoms.Count(x => x == a) > 1) name = a + (made.Atoms.Count(x => x.Element == e) + 1);
            made.Atoms.Add((name, e));
        }
        foreach (var text in bonds)
        {
            var match = Bond().Match(text);
            int a = match.Success ? made.Index(match.Groups[1].Value) : -1, b = match.Success ? made.Index(match.Groups[3].Value) : -1;
            if (!match.Success) { wrong.Add($"\"{text}\" is no bond: write two atoms with -, = or # between them: \"C1-C2\", \"C=O\"."); return null; }
            if (a < 0 || b < 0 || a == b) { wrong.Add($"the bond \"{text}\" joins {(a == b ? "an atom with itself" : $"\"{(a < 0 ? match.Groups[1].Value : match.Groups[3].Value)}\", which is not in \"atoms\"")}."); return null; }
            made.Bonds.Add((a, b, match.Groups[2].Value switch { "=" => 2, "#" or "≡" => 3, _ => 1 }));
        }
        made.Formula = data?[1] ?? made.Counted();
        if (data is null && m.At.Count > 0)
        {
            if (m.At.Count != made.Atoms.Count || m.At.Any(p => p.Count != 3)) { wrong.Add($"\"at\" gives a place [x, y, z] for each of the {made.Atoms.Count} atoms, in the same order."); return null; }
            made.Places = m.At.Select(p => new V3(p[0], p[1], p[2])).ToArray();
            var middle = made.Places.Aggregate(V3.Zero, (s, p) => s + p) / made.Places.Length;
            for (int k = 0; k < made.Places.Length; k++) made.Places[k] -= middle;
            return made;
        }
        if (made.Atoms.Count > 1 && Enumerable.Range(0, made.Atoms.Count).FirstOrDefault(k => !made.Bonds.Any(b => b.A == k || b.B == k), -1) is >= 0 and var loose) { wrong.Add($"the atom \"{made.Atoms[loose].Name}\" has no bond: add one, or give the places of all atoms in \"at\"."); return null; }
        made.Work(data is { Length: > 4 } ? Rules(data[4]) : new(), data is { Length: > 5 } ? Rules(data[5]) : new(), data is { Length: > 6 } ? Rules(data[6]) : new());
        return made;
    }

    private static Dictionary<string, double> Rules(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return Enumerable.Range(0, words.Length / 2).ToDictionary(k => words[2 * k], k => double.Parse(words[2 * k + 1], CultureInfo.InvariantCulture));
    }

    public int Index(string name) { int k = Atoms.FindIndex(a => a.Name == name.Trim()); return k >= 0 ? k : Atoms.FindIndex(a => a.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)); }

    /// <summary>Carbon first, then hydrogen, then the rest by their letters.</summary>
    private string Counted()
    {
        var all = Atoms.GroupBy(a => a.Element.Symbol).ToDictionary(g => g.Key, g => g.Count());
        bool carbon = all.ContainsKey("C");
        return string.Concat(all.OrderBy(p => carbon && p.Key == "C" ? 0 : carbon && p.Key == "H" ? 1 : 2).ThenBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + (p.Value > 1 ? string.Concat(p.Value.ToString(CultureInfo.InvariantCulture).Select(c => (char)('₀' + (c - '0')))) : "")));
    }

    public double Length(int a, int b) => (Places[a] - Places[b]).Length;
    public double Angle(int a, int middle, int b) => (Places[a] - Places[middle]).AngleTo(Places[b] - Places[middle]);

    // ------------------------------------------------------------------ where they are

    /// <summary>Usual lengths, in ångström.</summary>
    private static readonly Dictionary<string, double> Usual = Rules("H-H 0.74 C-H 1.09 N-H 1.01 O-H 0.96 C-C 1.54 C=C 1.34 C#C 1.20 C-N 1.47 C=N 1.28 C#N 1.16 C-O 1.43 C=O 1.21 C#O 1.13 N-N 1.45 N=N 1.25 N#N 1.10 O-O 1.48 O=O 1.21 C-F 1.35 C-Cl 1.77 C-Br 1.94 C-I 2.14 S-H 1.34 C-S 1.82 C=S 1.60 S=O 1.43 S-O 1.58 P-H 1.42 P=O 1.48 P-O 1.60 F-H 0.92 Cl-H 1.27 Br-H 1.41 I-H 1.61 N-O 1.40 N=O 1.21 Si-H 1.48 Si-O 1.63");

    private static readonly double Even = Math.Acos(-1 / 3.0) * 180 / Math.PI;

    /// <summary>
    /// The places follow from the lengths of the bonds and from the electrons round each atom: what is bound to it, and its
    /// pairs that bind nothing, keep as far apart as they can. Measured values are used where they are known.
    /// </summary>
    private void Work(Dictionary<string, double> lengths, Dictionary<string, double> angles, Dictionary<string, double> turns)
    {
        int n = Atoms.Count;
        var near = Enumerable.Range(0, n).Select(_ => new List<(int To, int Order)>()).ToArray();
        foreach (var (a, b, order) in Bonds) { near[a].Add((b, order)); near[b].Add((a, order)); }
        string E(int k) => Atoms[k].Element.Symbol;
        double Long(int a, int b, int order)
        {
            string sign = order == 1 ? "-" : order == 2 ? "=" : "#";
            foreach (var key in new[] { Atoms[a].Name + sign + Atoms[b].Name, Atoms[b].Name + sign + Atoms[a].Name, E(a) + sign + Atoms[b].Name, E(b) + sign + Atoms[a].Name, E(a) + sign + E(b), E(b) + sign + E(a) }) if (lengths.TryGetValue(key, out double v)) return v;
            foreach (var key in new[] { E(a) + sign + E(b), E(b) + sign + E(a) }) if (Usual.TryGetValue(key, out double v)) return v;
            return (Atoms[a].Element.Bond + Atoms[b].Element.Bond) * (order == 1 ? 1 : order == 2 ? 0.87 : 0.79);
        }
        var bound = new Dictionary<(int, int), double>();
        foreach (var (a, b, order) in Bonds) bound[(a, b)] = bound[(b, a)] = Long(a, b, order);
        // How many bonds lead from one atom to another without the ones between.
        int Way(int from, int to, params int[] without)
        {
            var far = new Dictionary<int, int> { [from] = 0 };
            var next = new Queue<int>(new[] { from });
            while (next.TryDequeue(out int k)) { if (k == to) return far[k]; foreach (var (other, _) in near[k]) if (!without.Contains(other) && far.TryAdd(other, far[k] + 1)) next.Enqueue(other); }
            return 99;
        }
        int[] free = Enumerable.Range(0, n).Select(k => Atoms[k].Element is { Outer: > 0, Number: > 2 } e ? Math.Max(0, (e.Outer - near[k].Sum(b => b.Order)) / 2) : 0).ToArray();
        double Between(int c, int i, int j)
        {
            var (a, b) = (near[c][i], near[c][j]);
            foreach (var key in new[] { $"{E(a.To)}-{E(c)}-{E(b.To)}", $"{E(b.To)}-{E(c)}-{E(a.To)}" }) if (angles.TryGetValue(key, out double v)) return v;
            int ring = Way(a.To, b.To, c) + 2, groups = near[c].Count + free[c], pairs = free[c];
            if (ring is 3) return 60;
            if (ring is 4) return 90;
            if (ring is 5 && groups <= 4) return groups == 3 ? 108 : 105;
            bool heavy = Atoms[c].Element.Number > 10, light = E(a.To) == "H" && E(b.To) == "H";
            switch (groups)
            {
                case 2: return 180;
                case 3:
                    if (pairs == 1) return heavy ? 119 : 117.5;
                    int doubles = near[c].Count(x => x.Order == 2);
                    return doubles == 1 && ring > 9 ? a.Order == 2 || b.Order == 2 ? 121.5 : 117 : 120;
                case 4: return pairs == 0 ? Even : heavy ? light ? 93 : 101 : pairs == 1 ? 107 : 104.5;
                case 5 or 6:
                {
                    // Which places are left when the pairs have taken theirs: round the middle of five; opposite each other in six.
                    var open = groups == 5 ? new[] { 0, 1, 2, 3, 4 }.Take(5 - pairs).ToList() : new[] { 2, 3, 4, 5, 1, 0 }.Take(6 - pairs).Order().ToList();
                    if (groups == 6 && pairs == 0) open = new() { 0, 1, 2, 3, 4, 5 };
                    V3 Slot(int s) => groups == 5 ? s < 2 ? new(0, 0, s == 0 ? 1 : -1) : new(Math.Cos((s - 2) * 2 * Math.PI / 3), Math.Sin((s - 2) * 2 * Math.PI / 3), 0) : V3.Zero.With(2 - s / 2, s % 2 == 0 ? 1 : -1);
                    return Slot(open[i]).AngleTo(Slot(open[j]));
                }
                default: return 0;
            }
        }
        var hold = new Dictionary<(int, int), double>();
        void Hold(int a, int b, double far) => hold.TryAdd(a < b ? (a, b) : (b, a), far);
        foreach (var (a, b, _) in Bonds) Hold(a, b, bound[(a, b)]);
        // Three in one line: near a straight angle the lengths hardly feel that it is bent, so the middle one is put on the line itself.
        var straight = new List<(int A, int Middle, int B, double Share)>();
        for (int c = 0; c < n; c++)
            for (int i = 0; i < near[c].Count; i++)
                for (int j = i + 1; j < near[c].Count; j++)
                    if (Between(c, i, j) is > 0 and var angle)
                    {
                        double p = bound[(c, near[c][i].To)], q = bound[(c, near[c][j].To)];
                        Hold(near[c][i].To, near[c][j].To, Math.Sqrt(Math.Max(0, p * p + q * q - 2 * p * q * Math.Cos(angle * Math.PI / 180))));
                        if (angle > 179.9) straight.Add((near[c][i].To, c, near[c][j].To, p / (p + q)));
                    }
        // And an atom whose three neighbours lie round it in one plane is put into that plane.
        var level = Enumerable.Range(0, n).Where(c => near[c].Count == 3 && Between(c, 0, 1) + Between(c, 1, 2) + Between(c, 0, 2) > 359.5).Select(c => (Middle: c, A: near[c][0].To, B: near[c][1].To, C: near[c][2].To)).ToList();
        // Two atoms with a double bond between them do not turn: all that hangs on them lies in one plane.
        foreach (var (a, b, order) in Bonds)
        {
            if (order != 2 || near[a].Count + free[a] != 3 || near[b].Count + free[b] != 3) continue;
            var left = near[a].Where(x => x.To != b).OrderByDescending(x => Atoms[x.To].Element.Number).ThenBy(x => x.To).ToList();
            var right = near[b].Where(x => x.To != a).OrderByDescending(x => Atoms[x.To].Element.Number).ThenBy(x => x.To).ToList();
            for (int i = 0; i < left.Count; i++)
                for (int j = 0; j < right.Count; j++)
                {
                    bool ring = Way(left[i].To, right[j].To, a, b) < 7, other = left.Any(x => right.Any(y => Way(x.To, y.To, a, b) < 7));
                    // In a ring what belongs to it lies on one side; else the heaviest two lie across from each other.
                    bool same = other ? ring || left.Count > 1 && right.Count > 1 && !left.Any(x => Way(x.To, right[j].To, a, b) < 7) && !right.Any(y => Way(left[i].To, y.To, a, b) < 7) : i != j;
                    double At(int c, int to, int from) { int p = near[c].FindIndex(x => x.To == to), q = near[c].FindIndex(x => x.To == from); return Between(c, p, q) * Math.PI / 180; }
                    double ta = At(a, left[i].To, b), tb = At(b, right[j].To, a), l = bound[(a, b)], pa = bound[(a, left[i].To)], pb = bound[(b, right[j].To)];
                    double dx = l - pb * Math.Cos(tb) - pa * Math.Cos(ta), dy = pb * Math.Sin(tb) * (same ? 1 : -1) - pa * Math.Sin(ta);
                    Hold(left[i].To, right[j].To, Math.Sqrt(dx * dx + dy * dy));
                }
        }
        foreach (var (key, degrees) in turns)
        {
            var who = key.Split('-').Select(Index).ToArray();
            double l1 = bound[(who[0], who[1])], l2 = bound[(who[1], who[2])], l3 = bound[(who[2], who[3])];
            double t1 = Angled(who[0], who[1], who[2]) * Math.PI / 180, t2 = Angled(who[1], who[2], who[3]) * Math.PI / 180, turn = degrees * Math.PI / 180;
            V3 p = new(l1 * Math.Cos(t1), l1 * Math.Sin(t1), 0), q = new(l2 - l3 * Math.Cos(t2), l3 * Math.Sin(t2) * Math.Cos(turn), l3 * Math.Sin(t2) * Math.Sin(turn));
            Hold(who[0], who[3], (p - q).Length);
            double Angled(int x, int c, int y) => Between(c, near[c].FindIndex(b => b.To == x), near[c].FindIndex(b => b.To == y));
        }
        // Everything pulls itself into place; what is not held keeps away from the rest, so that nothing stands in the way of another.
        double least = double.PositiveInfinity;
        for (int go = 0; go < 8 && least > 0.004; go++)
        {
            var p = new V3[n];
            var put = new bool[n];
            double Chance(int k) { double v = Math.Sin((k + 1) * 12.9898 + go * 78.233) * 43758.5453; return v - Math.Floor(v); }
            for (int k = 0; k < n; k++)
            {
                double z = 2 * Chance(3 * k) - 1, a = 2 * Math.PI * Chance(3 * k + 1), r = Math.Sqrt(1 - z * z);
                int from = near[k].Where(b => put[b.To]).Select(b => b.To).DefaultIfEmpty(-1).First();
                p[k] = (from < 0 ? V3.Zero : p[from]) + new V3(r * Math.Cos(a), r * Math.Sin(a), z) * 1.3;
                put[k] = true;
            }
            // The last rounds are for what is all but flat: it is made flat, because the lengths hardly feel the little that is left.
            const int all = 2600, last = 300;
            for (int round = 0; round < all + last; round++)
            {
                if (round == all)
                {
                    var heart = p.Aggregate(V3.Zero, (s, q) => s + q) / n;
                    var (ways, wide) = Axes(p.Select(q => q - heart).ToList());
                    if (level.Count == 0 || wide[2] > 0.02 * wide[1]) break;
                    for (int k = 0; k < n; k++) p[k] -= ways[2] * ways[2].Dot(p[k] - heart);
                }
                double push = round < all * 0.6 ? 0.035 * (1 - round / (all * 0.6)) : 0;
                if (push > 0)
                    for (int i = 0; i < n; i++) for (int j = i + 1; j < n; j++)
                        if (!hold.ContainsKey((i, j)) && p[i] - p[j] is var d && d.Length is > 1e-6 and < 9 and var far) { var move = d / far * (push / (far * far)); p[i] += move; p[j] -= move; }
                foreach (var ((i, j), far) in hold)
                {
                    var d = p[i] - p[j];
                    double now = Math.Max(1e-6, d.Length);
                    var move = d / now * ((far - now) * 0.5);
                    p[i] += move;
                    p[j] -= move;
                }
                foreach (var (a, middle, b, share) in straight)
                {
                    var move = (p[a].To(p[b], share) - p[middle]) * 0.5;
                    p[middle] += move;
                    p[a] -= move * 0.5;
                    p[b] -= move * 0.5;
                }
                foreach (var (middle, a, b, third) in level)
                {
                    V3 up = (p[b] - p[a]).Cross(p[third] - p[a]).Unit, move = up * (up.Dot(p[middle] - p[a]) * 0.5);
                    p[middle] -= move;
                    p[a] += move / 3;
                    p[b] += move / 3;
                    p[third] += move / 3;
                }
            }
            double off = hold.Count == 0 ? 0 : hold.Max(h => Math.Abs((p[h.Key.Item1] - p[h.Key.Item2]).Length - h.Value));
            if (off < least) (least, Places) = (off, p);
        }
        Upright(near);
    }

    /// <summary>Turned to where it is seen best: long ones along x, flat ones towards the viewer, one that has an axis with that upright.</summary>
    private void Upright(List<(int To, int Order)>[] near)
    {
        int n = Atoms.Count;
        var middle = Places.Aggregate(V3.Zero, (s, p) => s + p) / n;
        for (int k = 0; k < n; k++) Places[k] -= middle;
        if (n == 1) return;
        var (ways, wide) = Axes(Places);
        V3 x = ways[0], z = ways[1], y;
        bool flat = wide[2] < 1e-3 * wide[0], line = wide[1] < 1e-3 * wide[0];
        int centre = Enumerable.Range(0, n).MaxBy(k => near[k].Count);
        bool one = near[centre].Count == n - 1;
        bool Same(double a, double b) => Math.Abs(a - b) < 0.04 * Math.Max(a, b);
        if (!line && !flat && one)
        {
            if (Same(wide[0], wide[2])) { z = (Places[near[centre][0].To] - Places[centre]).Unit; x = (Places[near[centre][1].To] - Places[centre]).Unit; if (Math.Abs(x.Dot(z)) > 0.95) x = (Places[near[centre][2].To] - Places[centre]).Unit; }
            else if (Same(wide[0], wide[1])) { z = ways[2]; x = (Places[near[centre][0].To] - Places[centre]).Unit; if (Math.Abs(x.Dot(z)) > 0.95) x = (Places[near[centre][2].To] - Places[centre]).Unit; }
            else if (Same(wide[1], wide[2])) { z = ways[0]; x = near[centre].Select(b => (Places[b.To] - Places[centre]).Unit).MinBy(v => Math.Abs(v.Dot(z))); }
        }
        x = (x - z * x.Dot(z)).Unit;
        y = z.Cross(x);
        // The heavier part on top, and to the right.
        double up = 0, right = 0;
        for (int k = 0; k < n; k++) { double heavy = Atoms[k].Element.Number; up += heavy * Places[k].Dot(z); right += heavy * Places[k].Dot(x); }
        if (up < -1e-6) (z, y) = (-z, -y);
        if (right < -1e-6) (x, y) = (-x, -y);
        for (int k = 0; k < n; k++) Places[k] = new V3(Places[k].Dot(x), Places[k].Dot(y), Places[k].Dot(z));
    }

    /// <summary>The three ways in which points lie furthest apart, and how far, largest first.</summary>
    internal static (V3[] Ways, double[] Wide) Axes(IReadOnlyList<V3> points)
    {
        var a = new double[3, 3];
        foreach (var p in points) for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) a[i, j] += p[i] * p[j];
        var v = new double[3, 3];
        for (int i = 0; i < 3; i++) v[i, i] = 1;
        // Turned in the plane of two axes at a time until nothing is left beside the diagonal.
        for (int round = 0; round < 60; round++)
            for (int i = 0; i < 2; i++)
                for (int j = i + 1; j < 3; j++)
                {
                    if (Math.Abs(a[i, j]) < 1e-15) continue;
                    double turn = 0.5 * Math.Atan2(2 * a[i, j], a[i, i] - a[j, j]), c = Math.Cos(turn), s = Math.Sin(turn);
                    for (int k = 0; k < 3; k++) (a[k, i], a[k, j]) = (c * a[k, i] + s * a[k, j], -s * a[k, i] + c * a[k, j]);
                    for (int k = 0; k < 3; k++) (a[i, k], a[j, k]) = (c * a[i, k] + s * a[j, k], -s * a[i, k] + c * a[j, k]);
                    for (int k = 0; k < 3; k++) (v[k, i], v[k, j]) = (c * v[k, i] + s * v[k, j], -s * v[k, i] + c * v[k, j]);
                }
        var order = new[] { 0, 1, 2 }.OrderByDescending(k => a[k, k]).ToArray();
        return (order.Select(k => new V3(v[0, k], v[1, k], v[2, k])).ToArray(), order.Select(k => a[k, k]).ToArray());
    }
}

/// <summary>A molecule in balls and sticks, or as large as it is, turning slowly.</summary>
internal sealed class SolidMoleculeView : SolidView
{
    private SolidStructure? _s;
    private SolidThing _thing = null!;
    private readonly NumberTrack _filled = new(0);
    private NumberTrack[] _quiet = Array.Empty<NumberTrack>();
    private (SolidTag Tag, double At)? _angle;
    private double _small = 1;
    private readonly List<SolidTag> _letters = new();

    private double Radius(int k, double filled) { double big = _s!.Atoms[k].Element.Big; return big * (0.27 + 0.73 * filled) - (1 - filled) * (_s.Atoms[k].Element.Number == 1 ? 0.03 : 0); }

    public override void Build(SolidStage stage)
    {
        var m = stage.Solid.Molecule!;
        _s = SolidStructure.Of(m, stage.Wrong);
        if (_s is null) return;
        var s = _s;
        bool Filled(string? style) => style?.Trim().ToLowerInvariant() == "filled";
        _filled.First = Filled(m.Style) ? 1 : 0;

        _quiet = s.Atoms.Select(_ => new NumberTrack(0)).ToArray();
        stage.View = (-34, 14);
        if (stage.Solid.Ground is null) stage.Floor = SolidFloor.Shadow;
        bool moves = stage.Solid.Camera?.Spin is not null || stage.Solid.Steps.Any(x => x.Camera is { } c && (c.Circle ?? c.Spin) is not null);
        double spin = m.Spin ?? (moves ? 0 : 11);
        if (spin != 0) stage.Eye.Spin(0.4, spin);

        const string grey = "#A9B3C0";
        var sticks = new List<(int A, int B, SolidPart Part)>();
        foreach (var (a, b, order) in s.Bonds)
        {
            V3 p = s.Places[a], q = s.Places[b], way = (q - p).Unit;
            // Two or three sticks lie side by side in the plane of what is beside them, where they are seen.
            V3 beside = s.Bonds.SelectMany(o => o.A == a && o.B != b ? new[] { s.Places[o.B] - p } : o.B == a && o.A != b ? new[] { s.Places[o.A] - p } : o.A == b && o.B != a ? new[] { s.Places[o.B] - q } : o.B == b && o.A != a ? new[] { s.Places[o.A] - q } : Array.Empty<V3>()).Select(v => v - way * v.Dot(way)).Where(v => v.Length > 0.1).DefaultIfEmpty(Math.Abs(way.Z) > 0.9 ? V3.Right : V3.Up).First();
            beside = (beside - way * beside.Dot(way)).Unit;
            double r = order == 1 ? 0.085 : order == 2 ? 0.062 : 0.05, off = order == 2 ? 0.125 : 0.155;
            foreach (double at in order == 1 ? new[] { 0.0 } : order == 2 ? new[] { -off, off } : new[] { -off, 0, off })
                sticks.Add((a, b, SolidShapesView.Stick(p + beside * at, q + beside * at, r) with { Color = (grey, grey, 1), Lines = 0, Material = SolidMaterial.Plain with { Rough = 0.5, Coat = 0.2 } }));
        }
        int round = s.Atoms.Count > 40 ? 48 : 96;
        // Filled atoms are much larger: the whole is drawn smaller then, so that both views fill the picture.
        double Reaches(double filled) => Math.Max(0.5, s.Places.Select((p, k) => p.Length + Radius(k, filled)).Max());
        bool both = stage.Solid.Steps.Any(x => x.Style is not null);
        _small = Reaches(0) / Reaches(1);
        _thing = new SolidThing
        {
            Name = "molecule", Said = "molecule", Grows = false, Alive = stage.Solid.Steps.Any(x => x.Style is not null || x.Lit is not null),
            Spot = (_, _) => V3.Zero,
            Reach = t => s.Places.SelectMany((p, k) => new[] { V3.Right, -V3.Right, V3.Away, -V3.Away, V3.Up, -V3.Up }.Select(d => p + d * Radius(k, _filled.At(t)))),
            Local = t =>
            {
                double filled = _filled.At(t);
                var parts = new List<SolidPart>();
                for (int k = 0; k < s.Atoms.Count; k++)
                {
                    double r = Radius(k, filled);
                    string colour = s.Atoms[k].Element.Color;
                    parts.Add(new SolidPart(SolidShapes.Ball(round), Placing.Moved(s.Places[k]).After(Placing.Sized(r, r, r))) { Color = (colour, colour, 1), Lines = 0, Quiet = _quiet[k].At(t), Material = SolidMaterial.Plain with { Rough = 0.36, Coat = 0.45 } });
                }
                if (filled < 0.98) foreach (var (a, b, part) in sticks) parts.Add(part with { Quiet = Math.Max(_quiet[a].At(t), _quiet[b].At(t)) });
                return new(parts, Array.Empty<SolidLine>());
            },
        };
        if (both && _filled.First > 0) _thing.Size.First = _small;
        stage.Things.Add(_thing);
        foreach (var (name, e) in s.Atoms) { stage.Known.Add(name); stage.Known.Add(e.Symbol); stage.Known.Add(e.Name); }

        // How large the balls come out in the picture, about: letters only where they fit on them.
        double each = (stage.Tall ? 360 : 290) / Reaches(both ? 0 : _filled.First);
        double Fits(int k) => Radius(k, 0) * each * (s.Atoms[k].Element.Symbol.Length > 1 ? 0.92 : 1.12);
        if (m.Letters ?? s.Atoms.Select((_, k) => Fits(k)).Min() >= 19)
            for (int i = 0; i < s.Atoms.Count; i++)
            {
                int k = i;
                var e = s.Atoms[k].Element;
                string ink = FigureInks.Contrast(e.Color, "#0F172A") > FigureInks.Contrast(e.Color, "#FFFFFF") * 0.8 ? "#0F172A" : "#FFFFFF";
                stage.Tags.Add(new SolidTag
                {
                    Name = s.Atoms[k].Name, Text = e.Symbol, Thing = _thing, Upon = true, Ink = ink, Size = Math.Clamp(Fits(k), 20, 46), Font = "semibold",
                    Place = t => { V3 at = _thing.At(t).Of(s.Places[k]); return at + (stage.CameraAt(t).Eye - at).Unit * (Radius(k, _filled.At(t)) * _thing.Size.At(t) * 1.03); }, Middle = _ => V3.Zero,
                    // Balls that run into one another have no room for letters.
                    First = _filled.First < 0.5 || m.Letters == true,
                });
                _letters.Add(stage.Tags[^1]);
            }
        string words = m.Label ?? (s.Name is null ? "" : s.Formula);
        if (words.Length > 0)
        {
            stage.Top += 54;
            var label = stage.Sheet.Label(stage.Sheet.Width / 2, 30, stage.Sheet.Width - 40, words, 36, stage.LabelInk, "center", "semibold");
            (label.Name, label.Layer) = ("formula", 6);
        }
        if (m.Legend ?? true) Legend(stage, s.Atoms.Select(a => a.Element).Distinct().OrderByDescending(e => e.Number == 1 ? -1 : e.Number).Take(6).ToList());
    }

    private static void Legend(SolidStage stage, List<SolidElement> all)
    {
        double y = stage.Sheet.Height - stage.NoteRoom - 26, gap = 46;
        double Wide(SolidElement e) => 36 + FigureKit.WidthOf(e.Name, 27);
        double x = (stage.Sheet.Width - all.Sum(Wide) - gap * (all.Count - 1)) / 2;
        foreach (var e in all)
        {
            var dot = stage.Sheet.Box(x + 13, y, 26, 26, "", e.Color, stage.QuietInk);
            (dot.Corner, dot.Thick, dot.Name, dot.Layer) = (13, 1.4, "legend", 5);
            var word = stage.Sheet.Label(x + 36, y, Wide(e) - 20, e.Name, 27, stage.LabelInk, "left");
            (word.Name, word.Layer) = ("legend", 5);
            x += Wide(e) + gap;
        }
        stage.Foot += 58;
    }

    public override double Takes(SolidStage stage, SolidStep step) => step.Style is not null ? step.Seconds ?? 1.2 : step.Angle is not null ? 0.8 : 0;

    public override void Do(SolidStage stage, SolidStep step, double t, double seconds, Ease ease)
    {
        if (_s is not { } s) return;
        string where = $"step {stage.Times.ToList().IndexOf(t) + 1}: ";
        if (step.Style is { } style)
        {
            bool full = style.Trim().ToLowerInvariant() == "filled";
            double takes = step.Seconds ?? 1.2;
            _filled.Set(t, full ? 1 : 0, takes, ease);
            _thing.Size.Set(t, full ? _small : 1, takes, ease);
            if (stage.Solid.Molecule!.Letters != true) foreach (var letter in _letters) letter.Switches.Add((full ? t : t + takes * 0.8, !full));
            if (full && _angle is { } shown) { shown.Tag.Switches.Add((t, false)); _angle = null; }
        }
        // One atom, or all of one element, lit for this step.
        var lit = (step.Lit ?? new()).SelectMany(name => Enumerable.Range(0, s.Atoms.Count).Where(k => s.Atoms[k].Name == name || s.Atoms[k].Element.Symbol == name || s.Atoms[k].Element.Name.Equals(name, StringComparison.OrdinalIgnoreCase))).ToHashSet();
        for (int k = 0; k < s.Atoms.Count; k++) { double to = lit.Count > 0 && !lit.Contains(k) ? 1 : 0; if (_quiet[k].Last != to) _quiet[k].Set(t, to, 0.4, Ease.Smooth); }
        if (step.Angle is not { Count: > 0 } names) return;
        var who = names.Select(s.Index).ToList();
        if (who.IndexOf(-1) is >= 0 and var lost) { stage.Wrong.Add($"{where}\"angle\" names \"{names[lost]}\", and there is no such atom: use {SolidStage.Few(s.Atoms.Select(a => a.Name))}."); return; }
        if (names.Count is < 2 or > 3 || who.Any(k => k < 0)) { stage.Wrong.Add($"{where}\"angle\" takes three atoms with the middle one in the middle ([\"H1\", \"O\", \"H2\"]), or two for how far apart they are: use {SolidStage.Few(s.Atoms.Select(a => a.Name))}."); return; }
        if (_angle is { } before) before.Tag.Switches.Add((t, false));
        string words = who.Count == 3 ? Solids.Number(Math.Round(s.Angle(who[0], who[1], who[2]), 1), 1) + "°" : (s.Length(who[0], who[1])).ToString("0.00", CultureInfo.InvariantCulture) + " Å";
        V3 a = s.Places[who[0]], b = s.Places[who[^1]], c = who.Count == 3 ? s.Places[who[1]] : (a + b) / 2, place;
        var lines = new List<SolidLine>();
        if (who.Count == 3)
        {
            V3 u = (a - c).Unit, v = (b - c).Unit, square = u.Cross(v);
            double turn = u.AngleTo(v), r = Math.Min((a - c).Length, (b - c).Length) * 0.62;
            if (square.Length < 1e-6) square = Math.Abs(u.Z) > 0.9 ? V3.Right : -V3.Away;
            var arc = Enumerable.Range(0, 49).Select(k => c + Placing.Turned(square, turn * k / 48).Along(u) * r).ToList();
            lines.Add(new SolidLine(arc, "accent", 5.5) { Hidden = true });
            lines.Add(new SolidLine(new[] { a, c, b }, "accent", 3) { Hidden = true, Dashed = true });
            place = c + (arc[24] - c) * 1.12;
        }
        else
        {
            V3 way = (b - a).Unit, side = (V3.Up - way * V3.Up.Dot(way)) is { Length: > 0.2 } up ? up.Unit : V3.Right;
            double off = Math.Max(Radius(who[0], 0), Radius(who[1], 0)) + 0.12;
            lines.Add(new SolidLine(new[] { a + side * off, b + side * off }, "accent", 4) { Hidden = true });
            foreach (var p in new[] { a, b }) lines.Add(new SolidLine(new[] { p + side * (off - 0.07), p + side * (off + 0.07) }, "accent", 4) { Hidden = true });
            place = (a + b) / 2 + side * (off + 0.05);
        }
        var tag = new SolidTag { Name = "angle", Text = words, Thing = _thing, Side = "near", Inside = true, Ink = stage.LabelInk, Size = 34, First = false, Paper = true, Place = now => _thing.At(now).Of(place), Middle = now => _thing.At(now).Of(c) };
        tag.Switches.Add((t + 0.1, true));
        stage.Tags.Add(tag);
        foreach (var line in lines) _thing.Extras.Add((line, now => SolidTimes.Seen(tag.Times, now), null));
        _angle = (tag, t);
    }
}
