using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

public sealed partial class Chemistry
{
    /// <summary>A molecule by its name ("ethanol") or on one line ("CCO"): atoms, bonds and rings are laid out from it.</summary>
    public string? Structure { get; set; }
    /// <summary>"skeleton" (corners and ends of lines are carbon) or "atoms" (every atom has its letter).</summary>
    public string? Style { get; set; }
    /// <summary>Groups of the molecule that are lit and named one after the other: "hydroxyl", "benzene ring" …, or "all".</summary>
    [System.Text.Json.Serialization.JsonConverter(typeof(TextListConverter))] public List<string> Groups { get; set; } = new();
}

/// <summary>Letters, bonds and their places before they are put on a sheet, with a bond as the unit.</summary>
internal sealed class MolPicture
{
    /// <summary>How tall the letters are, in bonds.</summary>
    public const double Letter = 0.44;

    internal readonly record struct Rect(double L, double T, double R, double B)
    {
        public Rect Wider(double by) => new(L - by, T - by, R + by, B + by);
        public bool On(Rect o) => L < o.R && o.L < R && T < o.B && o.T < B;
    }

    /// <summary>What stands at an atom: its text from <c>Left</c> on, and the places its parts take; without text the bonds meet there.</summary>
    internal sealed class Look
    {
        public string? Text { get; set; }
        public double Left { get; set; }
        /// <summary>Hydrogens over or under the letter, when bonds leave no room beside it.</summary>
        public string? Second { get; set; }
        public double SecondY { get; set; }
        public List<Rect> Boxes { get; } = new();
        public Rect Core => Boxes[0];
    }

    public MolGraph Graph { get; }
    public bool All { get; }
    public Look[] Looks { get; }
    public Rect Size { get; }
    private readonly IReadOnlyList<IReadOnlyList<int>> _rings;

    /// <param name="turn">Degrees that a molecule on its own is turned by, so that it fits better.</param>
    public MolPicture(MolGraph g, bool all, double gap, double turn = 0, bool below = false)
    {
        (Graph, All, _rings) = (g, all, g.Rings());
        MolLayout.Place(g, all);
        if (turn != 0)
        {
            double c = Math.Cos(turn * Math.PI / 180), s = Math.Sin(turn * Math.PI / 180);
            foreach (var a in g.Atoms) (a.X, a.Y) = (a.X * c + a.Y * s, -a.X * s + a.Y * c);
        }
        Looks = new Look[g.Atoms.Count];
        int parts = g.Atoms.Select(a => a.Part).Distinct().Count();
        for (int i = 0; i < Looks.Length; i++) Looks[i] = LookOf(i, parts);
        // The molecules stand side by side, or under each other.
        double at = 0;
        foreach (var part in Enumerable.Range(0, g.Atoms.Count).GroupBy(i => g.Atoms[i].Part).OrderBy(p => p.Key))
        {
            var size = Around(part);
            foreach (int i in part) Shift(i, below ? -(size.L + size.R) / 2 : at - size.L, below ? at - size.T : -(size.T + size.B) / 2);
            at += (below ? size.B - size.T : size.R - size.L) + gap;
        }
        Size = Around(Enumerable.Range(0, g.Atoms.Count));
    }

    private void Shift(int i, double dx, double dy)
    {
        (Graph.Atoms[i].X, Graph.Atoms[i].Y) = (Graph.Atoms[i].X + dx, Graph.Atoms[i].Y + dy);
        for (int k = 0; k < Looks[i].Boxes.Count; k++) Looks[i].Boxes[k] = new(Looks[i].Boxes[k].L + dx, Looks[i].Boxes[k].T + dy, Looks[i].Boxes[k].R + dx, Looks[i].Boxes[k].B + dy);
    }

    private Rect Around(IEnumerable<int> atoms)
    {
        var all = atoms.SelectMany(i => Looks[i].Boxes.Append(new Rect(Graph.Atoms[i].X - 0.05, Graph.Atoms[i].Y - 0.05, Graph.Atoms[i].X + 0.05, Graph.Atoms[i].Y + 0.05))).ToList();
        return new(all.Min(b => b.L), all.Min(b => b.T), all.Max(b => b.R), all.Max(b => b.B));
    }

    private bool Named(int i)
    {
        var a = Graph.Atoms[i];
        if (All || a.Symbol != "C" || a.Charge != 0) return true;
        // In a very small molecule a line alone would say too little.
        var part = Graph.Atoms.Where(x => x.Part == a.Part && x.Symbol != "H").ToList();
        return part.Count <= 2 || part.Count(x => x.Symbol == "C") == 1;
    }

    internal static double Apart(double a, double b) { double d = Math.Abs(a - b) % 360; return d > 180 ? 360 - d : d; }

    /// <summary>The directions of an atom's bonds, in degrees with up as 90.</summary>
    public List<double> Directions(int i) => Graph.Next(i).Select(n => Math.Atan2(Graph.Atoms[i].Y - Graph.Atoms[n].Y, Graph.Atoms[n].X - Graph.Atoms[i].X) * 180 / Math.PI).ToList();

    private Look LookOf(int i, int parts)
    {
        var a = Graph.Atoms[i];
        var look = new Look();
        if (!Named(i)) return look;
        var bonds = Directions(i);
        double Free(double way) => bonds.Count == 0 ? 180 : bonds.Min(b => Apart(b, way));
        double w = ChemText.Width(a.Symbol, Letter), x = a.X - w / 2;
        const double up = 0.36 * Letter;
        look.Boxes.Add(new(a.X - w / 2, a.Y - up, a.X + w / 2, a.Y + up));
        string h = a.Hydrogens == 0 ? "" : a.Hydrogens == 1 ? "H" : $"H~{a.Hydrogens}~", charge = a.Charge == 0 ? "" : $"^{(Math.Abs(a.Charge) == 1 ? "" : Math.Abs(a.Charge))}{(a.Charge > 0 ? "+" : "−")}^";
        int side = 1;
        if (h.Length > 0)
        {
            if (bonds.Count == 0)
            {
                // Alone it is written as usual: H2O, but NH3 and CH4; the first of several turns its hydrogens away from the others.
                bool first = parts > 1 && a.Part == 0;
                side = a.Symbol is "O" or "S" or "F" or "Cl" or "Br" or "I" && (a.Charge >= 0 || first) ? -1 : 1;
            }
            else side = Free(0) >= 50 ? 1 : Free(180) >= 50 ? -1 : 0;
        }
        string before = "", after = "";
        if (side == 0)
        {
            bool over = Free(90) >= Free(-90);
            (look.Second, look.SecondY) = (h, over ? -0.92 * Letter : 0.92 * Letter);
            double hw = ChemText.Width(h, Letter);
            look.Boxes.Add(new(a.X - hw / 2, a.Y + look.SecondY - up, a.X + hw / 2, a.Y + look.SecondY + up));
            h = "";
        }
        if (h.Length > 0 && side < 0) before = h;
        else after = h;
        // The charge stands at the top right, or at the top left when a bond goes there.
        if (charge.Length > 0)
        {
            if (after.Length > 0 || Free(40) >= 32 || before.Length > 0) after += charge;
            else before = charge;
        }
        double bw = ChemText.Width(before, Letter), aw = ChemText.Width(after, Letter);
        look.Text = before + a.Symbol + after;
        look.Left = -w / 2 - bw;
        if (before.Length > 0) look.Boxes.Add(before == charge ? new(x - bw, a.Y - 0.72 * Letter, x, a.Y - 0.1 * Letter) : new(x - bw, a.Y - up, x, a.Y + up + 0.06));
        if (after.Length > 0)
        {
            double cw = after.EndsWith(charge, StringComparison.Ordinal) ? ChemText.Width(charge, Letter) : 0;
            if (aw - cw > 0.001) look.Boxes.Add(new(x + w, a.Y - up, x + w + aw - cw, a.Y + up + 0.06));
            if (cw > 0) look.Boxes.Add(new(x + w + aw - cw, a.Y - 0.72 * Letter, x + w + aw, a.Y - 0.1 * Letter));
        }
        return look;
    }

    // ------------------------------------------------------------------------------------------------ bonds

    /// <summary>How far a bond in a direction starts from the middle of an atom, so that it does not touch the letters.</summary>
    public double Cut(int i, double ux, double uy)
    {
        var look = Looks[i];
        if (look.Text is null) return 0;
        var a = Graph.Atoms[i];
        const double air = 0.075;
        double w = (look.Core.R - look.Core.L) / 2 * 1.12 + air, h = 0.36 * Letter * 1.12 + air, t = 1 / Math.Sqrt(ux * ux / (w * w) + uy * uy / (h * h));
        foreach (var box in look.Boxes.Skip(1))
        {
            var (from, to) = Through(box.Wider(air * 0.6), a.X, a.Y, ux, uy);
            if (to > 0 && from < t + 0.05) t = Math.Max(t, to);
        }
        return Math.Min(t, 0.7);
    }

    private static (double From, double To) Through(Rect b, double x, double y, double ux, double uy)
    {
        double from = double.NegativeInfinity, to = double.PositiveInfinity;
        foreach (var (p, u, lo, hi) in new[] { (x, ux, b.L, b.R), (y, uy, b.T, b.B) })
        {
            if (Math.Abs(u) < 1e-9) { if (p < lo || p > hi) return (1, -1); continue; }
            double t1 = (lo - p) / u, t2 = (hi - p) / u;
            from = Math.Max(from, Math.Min(t1, t2));
            to = Math.Min(to, Math.Max(t1, t2));
        }
        return from > to ? (1, -1) : (from, to);
    }

    /// <summary>The lines of a bond, each from one point to the other.</summary>
    public IEnumerable<(double X1, double Y1, double X2, double Y2)> Lines(MolBond b)
    {
        var (p, q) = (Graph.Atoms[b.A], Graph.Atoms[b.B]);
        double dx = q.X - p.X, dy = q.Y - p.Y, l = Math.Sqrt(dx * dx + dy * dy), ux = dx / l, uy = dy / l, nx = -uy, ny = ux;
        double from = Cut(b.A, ux, uy), to = l - Cut(b.B, -ux, -uy);
        bool named1 = Looks[b.A].Text is not null, named2 = Looks[b.B].Text is not null;
        (double, double, double, double) Line(double off, double less = 0) => (
            p.X + ux * (from + (named1 ? 0 : less)) + nx * off, p.Y + uy * (from + (named1 ? 0 : less)) + ny * off,
            p.X + ux * (to - (named2 ? 0 : less)) + nx * off, p.Y + uy * (to - (named2 ? 0 : less)) + ny * off);
        if (b.Order == 1) { yield return Line(0); yield break; }
        if (b.Order == 3) { yield return Line(0); yield return Line(0.13, 0.1); yield return Line(-0.13, 0.1); yield break; }
        // In a ring the second line is inside; beside a chain it is where more goes on; at an end there are two lines side by side.
        var ring = _rings.Where(r => r.Contains(b.A) && r.Contains(b.B)).OrderBy(r => r.Count == 6 ? 0 : 1).ThenByDescending(r => r.Zip(r.Skip(1).Append(r[0])).Count(z => Graph.Between(z.First, z.Second)?.Order == 2)).FirstOrDefault();
        double side = 0;
        if (ring is not null) side = Math.Sign((ring.Average(i => Graph.Atoms[i].X) - p.X) * nx + (ring.Average(i => Graph.Atoms[i].Y) - p.Y) * ny);
        else if (!All && Graph.Next(b.A).Count() > 1 && Graph.Next(b.B).Count() > 1 && !named1 && !named2)
        {
            double sum = Graph.Next(b.A).Concat(Graph.Next(b.B)).Where(n => !b.Has(n)).Sum(n => Math.Sign(Math.Round((Graph.Atoms[n].X - p.X) * nx + (Graph.Atoms[n].Y - p.Y) * ny, 3)));
            side = sum == 0 ? (ny > 0 ? 1 : -1) : Math.Sign(sum);
        }
        if (side == 0) { yield return Line(0.075); yield return Line(-0.075); yield break; }
        yield return Line(0);
        yield return Line(0.16 * side, 0.13);
    }

    // ------------------------------------------------------------------------------------------------ on a sheet

    internal sealed class Drawn
    {
        public List<Figure> Bonds { get; } = new();
        public List<Figure> Letters { get; } = new();
        public IEnumerable<Figure> All => Bonds.Concat(Letters);
    }

    private static string P(double x, double y) => FormattableString.Invariant($"{x:0.##},{y:0.##}");

    /// <summary>Where a point of the picture is on the sheet, when the picture's middle is at (<paramref name="cx"/>, <paramref name="cy"/>).</summary>
    public (double X, double Y) On(double x, double y, double cx, double cy, double scale) => (cx + (x - (Size.L + Size.R) / 2) * scale, cy + (y - (Size.T + Size.B) / 2) * scale);

    public Drawn Draw(FigureSheet sheet, double cx, double cy, double scale, string ink = "ink")
    {
        var made = new Drawn();
        var plain = new StringBuilder();
        var full = new StringBuilder();
        string At(double x, double y) { var (a, b) = On(x, y, cx, cy, scale); return P(a, b); }
        foreach (var b in Graph.Bonds)
        {
            if (b.Way == 0 || b.Order > 1) { foreach (var (x1, y1, x2, y2) in Lines(b)) plain.Append($"M{At(x1, y1)} L{At(x2, y2)} "); continue; }
            var (fx, fy, tx, ty) = Lines(b).First();
            double dx = tx - fx, dy = ty - fy, l = Math.Sqrt(dx * dx + dy * dy), nx = -dy / l, ny = dx / l;
            const double half = 0.095;
            if (b.Way > 0) full.Append($"M{At(fx, fy)} L{At(tx + nx * half, ty + ny * half)} L{At(tx - nx * half, ty - ny * half)} Z ");
            else for (int k = 1; k <= 7; k++) { double t = k / 7.0, o = half * t; plain.Append($"M{At(fx + dx * t + nx * o, fy + dy * t + ny * o)} L{At(fx + dx * t - nx * o, fy + dy * t - ny * o)} "); }
        }
        double thick = Math.Clamp(scale * 0.045, 3, 6);
        if (plain.Length > 0) made.Bonds.Add(sheet.Lines(plain.ToString().TrimEnd(), ink, "none", thick));
        if (full.Length > 0) made.Bonds.Add(sheet.Lines(full.ToString().TrimEnd(), ink, ink, 1.5));
        double size = Letter * scale;
        for (int i = 0; i < Looks.Length; i++)
        {
            if (Looks[i].Text is not { } text) continue;
            var (x, y) = On(Graph.Atoms[i].X, Graph.Atoms[i].Y, cx, cy, scale);
            void Write(string marked, double left, double yy)
            {
                var f = sheet.Label(left, yy - 0.064 * size, ChemText.Width(marked, size) + 6, marked, size, ink, "left", "semibold");
                f.Marks = true;
                made.Letters.Add(f);
            }
            Write(text, x + Looks[i].Left * scale, y);
            if (Looks[i].Second is { } h) Write(h, x - ChemText.Width(h, size) / 2, y + Looks[i].SecondY * scale);
        }
        return made;
    }

    /// <summary>A soft patch behind atoms, as path data: over their letters and along their bonds.</summary>
    public (string Data, bool Ring) Patch(IReadOnlyList<int> atoms, double cx, double cy, double scale)
    {
        string At(double x, double y) { var (a, b) = On(x, y, cx, cy, scale); return P(a, b); }
        if (_rings.FirstOrDefault(r => r.Count == atoms.Count && r.All(atoms.Contains)) is { } ring)
            return (string.Join(" ", ring.Select((i, k) => (k == 0 ? "M" : "L") + At(Graph.Atoms[i].X, Graph.Atoms[i].Y))) + " Z", true);
        var data = new StringBuilder();
        foreach (var b in Graph.Bonds) if (atoms.Contains(b.A) && atoms.Contains(b.B)) data.Append($"M{At(Graph.Atoms[b.A].X, Graph.Atoms[b.A].Y)} L{At(Graph.Atoms[b.B].X, Graph.Atoms[b.B].Y)} ");
        foreach (int i in atoms)
        {
            var a = Graph.Atoms[i];
            double l = a.X, r = a.X + 0.01;
            // Over the whole text, but for half of the first and the last letter, which the round ends of the line cover.
            if (Looks[i].Text is not null) { double w = (Looks[i].Core.R - Looks[i].Core.L) / 2; l = Math.Min(a.X, Looks[i].Boxes.Min(b => b.L) + w); r = Math.Max(a.X + 0.01, Looks[i].Boxes.Max(b => b.R) - w); }
            data.Append($"M{At(l, a.Y)} L{At(r, a.Y)} ");
            if (Looks[i].Second is not null) data.Append($"M{At(a.X, a.Y)} L{At(a.X, a.Y + Looks[i].SecondY)} ");
        }
        return (data.ToString().TrimEnd(), false);
    }
}

/// <summary>Molecules drawn from a short description, their groups by name, and mechanisms with curly arrows.</summary>
internal sealed class StructureView : ChemistryView
{
    public override string Name => "structure";
    public override string Takes => "name style groups";
    public override string TakesInSteps => "light arrows";
    public override string Guide => """
        structure: "ethanol" or "CCO": a molecule by its name or on one line, laid out by itself. Write the atoms but no hydrogens (they are added): CC(=O)O is ethanoic acid.
          = and # are double and triple bonds, branches stand in ( ), a number opens and closes a ring (C1CCCCC1), small letters make a benzene ring (c1ccccc1), R is the rest of a molecule.
          [OH-], [NH4+]: an atom with its hydrogens and charge; [H]: a hydrogen that is shown; a dot stands between two molecules; ^ before an atom: a wedge towards the viewer, _ a dashed bond away.
          Names: 
        """.TrimEnd() + " " + string.Join(", ", MolGraph.Names.Keys.Where(k => k is not ("carbonyl" or "amino" or "benzene ring"))) + ".\n" + """
          "style": "atoms" gives every atom its letter (water, ammonia and methane have it by themselves); "skeleton" leaves carbon as corners of the line.
          "groups": ["hydroxyl", "benzene ring"] or ["all"]: each is lit and named with one step. Or light what you want: "steps": [{ "light": "carboxyl" }, { "light": "C2 O1" }]. Atoms are counted for each element in the order they are written: C1, C2, O1.
          A mechanism: "structure": "[OH-].CBr", "steps": [{ "arrows": ["O1 -> C1", "C1-Br1 -> Br1"] }]. Each arrow moves two electrons, from a lone pair (O1) or a bond (C1-Br1) to an atom or a bond; what comes of it is worked out and drawn beside it, with its charges.
        """.TrimEnd();
    public override bool In(Chemistry c) => c.Structure is not null;

    // ------------------------------------------------------------------------------------------------ what it is

    /// <summary>Whether every atom is shown: when it is asked for, and in water, ammonia or methane, where one letter would say nothing.</summary>
    private static bool AllAtoms(Chemistry c)
    {
        if (c.Style is { Length: > 0 } style) return style.Trim().ToLowerInvariant() == "atoms";
        if (Mechanism(c) || MolGraph.Problem(c.Structure) is not null) return false;
        var g = MolGraph.Parse(c.Structure!);
        return g.Atoms.Count(a => a.Symbol != "H") <= 1 && g.Atoms.Any(a => a.Hydrogens > 1);
    }

    private static bool Mechanism(Chemistry c) => c.Steps.Any(s => s.Arrows.Count > 0);

    internal static MolGraph Graph(Chemistry c) => MolGraph.Parse(c.Structure!) is var g && AllAtoms(c) ? g.WithHydrogens() : g;

    /// <summary>What is lit: the atoms of each, with its name and a line about it; or what is wrong.</summary>
    internal static (List<(string? Name, IReadOnlyList<int> Atoms, string? Line)> Lit, string? Problem) Lights(Chemistry c, MolGraph g)
    {
        var made = new List<(string?, IReadOnlyList<int>, string?)>();
        var found = g.Found();
        (List<(string?, IReadOnlyList<int>, string?)>, string?) No(string why) => (made, why);
        string Has() => found.Count == 0 ? "it has none that is known here" : "it has " + string.Join(", ", found.Select(f => f.Name).Distinct());
        string? Take(string name)
        {
            var same = found.Where(f => f.Name == name).ToList();
            if (same.Count == 0) return $"the molecule has no {name} group: {Has()}.";
            var group = MolGraph.Groups.First(x => x.Name == name);
            string kind = group.Kind.Length == 0 ? "" : $": found in {group.Kind}";
            if (name == "hydroxyl" && same.All(s => g.Next(s.Atoms[0]).Any(n => g.Atoms[n].Symbol == "C" && found.Any(f => f.Name == "benzene ring" && f.Atoms.Contains(n))))) kind = " on a benzene ring: found in phenols";
            // Hydrogens that are atoms of their own belong to it too.
            bool With(int atom) => g.Atoms[atom].Symbol != "C" || name is "aldehyde" or "methyl";
            made.Add((name, same.SelectMany(s => s.Atoms.Concat(s.Atoms.Where(With).SelectMany(a => g.Next(a).Where(n => g.Atoms[n].Symbol == "H")))).Distinct().ToList(), $"*{char.ToUpperInvariant(name[0])}{name[1..]}*{(group.Written.Length > 0 ? $", {group.Written}" : "")}{kind}."));
            return null;
        }
        foreach (string text in c.Groups)
        {
            if (text.Trim().Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                var all = found.Select(f => f.Name).Distinct().Where(n => n != "methyl").ToList();
                if (all.Count == 0) return No($"\"groups\": the molecule has no group that is known here to light.");
                foreach (string n in all) Take(n);
                continue;
            }
            if (MolGraph.GroupName(text) is not { } name) return No($"\"groups\": \"{text}\" is not a group that is known: {string.Join(", ", MolGraph.Groups.Select(x => x.Name))}, or all.");
            if (Take(name) is { } wrong) return No($"\"groups\": {wrong}");
        }
        for (int k = 0; k < c.Steps.Count; k++)
        {
            if (c.Steps[k].Light is not { Length: > 0 } text) continue;
            if (MolGraph.GroupName(text) is { } name) { if (Take(name) is { } wrong) return No($"step {k + 1}, \"light\": {wrong}"); continue; }
            var atoms = new List<int>();
            foreach (string word in text.Split(new[] { ' ', ',', '-', '=', '#' }, StringSplitOptions.RemoveEmptyEntries))
            {
                try { atoms.Add(g.Atom(word, text)); }
                catch (ChemistryException ex) { return No($"step {k + 1}, \"light\": {ex.Message}{(word.Length > 3 ? $" Groups: {string.Join(", ", MolGraph.Groups.Select(x => x.Name))}." : "")}"); }
            }
            if (atoms.Count == 0) return No($"step {k + 1}: \"light\" is empty.");
            made.Add((null, atoms.Distinct().ToList(), null));
        }
        return (made, null);
    }

    /// <summary>The molecules after each step of a mechanism, the first as they are written.</summary>
    internal static (List<(MolGraph Before, IReadOnlyList<MolGraph.Move> Moves, MolGraph After, string Line)> Steps, string? Problem) Run(Chemistry c, MolGraph g)
    {
        var made = new List<(MolGraph, IReadOnlyList<MolGraph.Move>, MolGraph, string)>();
        for (int k = 0; k < c.Steps.Count; k++)
        {
            if (c.Steps[k].Arrows.Count == 0) return (made, $"step {k + 1} of the mechanism has no \"arrows\": write where electrons go, such as \"O1 -> C1\".");
            try
            {
                var moves = c.Steps[k].Arrows.Select(g.Arrow).ToList();
                var after = g.After(moves);
                made.Add((g, moves, after, Told(g, moves)));
                g = after;
            }
            catch (ChemistryException ex) { return (made, $"step {k + 1}: {ex.Message}"); }
        }
        return (made, null);
    }

    /// <summary>What the arrows of a step mean, in one sentence.</summary>
    internal static string Told(MolGraph g, IReadOnlyList<MolGraph.Move> moves)
    {
        string S(int i) => g.Atoms[i].Symbol;
        string Bond(int a, int b) => S(a) + (g.Between(a, b)?.Order switch { 2 => "=", 3 => "≡", _ => "–" }) + S(b);
        var parts = moves.Select(m =>
        {
            string from = m.FromB is { } b ? g.Between(m.FromA, b)!.Order == 1 ? $"the {Bond(m.FromA, b)} electrons" : $"a pair of the {Bond(m.FromA, b)} bond" : $"a lone pair of {S(m.FromA)}";
            if (m.ToB is not { } d) return $"{from} {(from.StartsWith("the", StringComparison.Ordinal) ? "go" : "goes")} to {S(m.ToA)}";
            bool more = g.Between(m.ToA, d) is not null;
            string s = from.StartsWith("the", StringComparison.Ordinal) ? "" : "s";
            return more ? $"{from} make{s} the {Bond(m.ToA, d)} bond {(g.Between(m.ToA, d)!.Order == 1 ? "double" : "triple")}" : $"{from} make{s} a bond with {S(d)}";
        }).ToList();
        string text = string.Join("; ", parts);
        return char.ToUpperInvariant(text[0]) + text[1..] + ".";
    }

    /// <summary>A sentence that is too long for one line goes on two, broken between its parts.</summary>
    private static string Lines(string text, double size, double room)
    {
        if (ChemText.Width(text, size, false) <= room * 0.97) return text;
        int best = -1;
        for (int at = text.IndexOf("; ", StringComparison.Ordinal); at >= 0; at = text.IndexOf("; ", at + 1, StringComparison.Ordinal))
            if (best < 0 || Math.Abs(at - text.Length / 2) < Math.Abs(best - text.Length / 2)) best = at;
        return best < 0 ? text : text[..(best + 1)] + "\n" + text[(best + 2)..];
    }

    public override IEnumerable<string> Problems(Chemistry c)
    {
        if (c.Style is { Length: > 0 } style && style.Trim().ToLowerInvariant() is not ("atoms" or "skeleton")) { yield return $"\"style\" is \"skeleton\" or \"atoms\", not \"{style}\"."; yield break; }
        if (MolGraph.Problem(c.Structure) is { } wrong) { yield return $"\"structure\": {wrong}"; yield break; }
        var g = Graph(c);
        if (c.Groups.Count > 0 && c.Steps.Any(s => s.Light is { Length: > 0 } || s.Arrows.Count > 0)) { yield return "light the groups with \"groups\" or with the steps, not with both."; yield break; }
        List<MolGraph> all = new() { g };
        if (Mechanism(c))
        {
            if (c.Steps.Any(s => s.Light is { Length: > 0 })) { yield return "a step of a mechanism has \"arrows\", not \"light\"."; yield break; }
            var (steps, bad) = Run(c, g);
            if (bad is not null) { yield return bad; yield break; }
            all.AddRange(steps.Select(s => s.After));
        }
        else
        {
            var (lit, bad) = Lights(c, g);
            if (bad is not null) { yield return bad; yield break; }
            foreach (var more in TooMany(c, c.Groups.Count > 0 ? lit.Count : Math.Max(1, c.Steps.Count))) yield return more;
            for (int k = 0; k < c.Steps.Count; k++) if (c.Groups.Count == 0 && string.IsNullOrWhiteSpace(c.Steps[k].Light) && c.Steps.Count > 1) yield return $"step {k + 1} has nothing to show: write \"light\" with a group or atoms.";
        }
        foreach (bool tall in new[] { false, true })
            foreach (var m in all)
            {
                string? flat = null;
                double scale = 0;
                try { scale = Fit(m, AllAtoms(c), Room(tall, Mechanism(c)), Mechanism(c), tall).Scale; }
                catch (ChemistryException ex) { flat = ex.Message; }
                if (flat is not null) { yield return $"\"structure\": {flat}"; yield break; }
                if (scale * MolPicture.Letter < (tall ? 19 : 20)) { yield return $"\"structure\": the molecule is too large to be read {(tall ? "in an upright picture" : "in one picture")}: show a part of it, with R for the rest{(AllAtoms(c) ? ", or take the style \"skeleton\"" : "")}."; yield break; }
            }
    }

    private static string Title(Chemistry c) => c.Name is { Length: > 0 } name ? name : MolGraph.Names.ContainsKey(c.Structure!.Trim()) ? c.Structure.Trim() : "";

    private static bool Whole(MolGraph g) => g.Atoms.All(a => a.Element is not null);

    public override string? Describe(Chemistry c)
    {
        var g = Graph(c);
        string what = List(g.Atoms.Select(a => a.Part).Distinct().Select(p => ChemicalFormula.Try(g.Formula(p)) is { } f ? f.Shown : "a molecule with R for the rest").ToList());
        if (Mechanism(c))
        {
            var (steps, _) = Run(c, g);
            string end = List(steps[^1].After.Atoms.Select(a => a.Part).Distinct().Select(p => ChemicalFormula.Try(steps[^1].After.Formula(p)) is { } f ? f.Shown : "R with its new group").ToList());
            return $"A mechanism from {what} to {end}, with curly arrows for the electrons. {string.Join(" ", steps.Select(s => s.Line))}";
        }
        var (lit, _) = Lights(c, g);
        var names = lit.Where(l => l.Name is not null).Select(l => l.Name!).ToList();
        string whole = MolGraph.GroupName(c.Structure!) is { } group && !Whole(g) ? $"The {group} group, with R for the rest of the molecule" : $"The structure of {(Title(c) is { Length: > 0 } t ? $"{t}, {what}" : what)}";
        bool corners = !AllAtoms(c) && new MolPicture(g, false, 1).Looks.Any(l => l.Text is null);
        return $"{whole}, drawn {(AllAtoms(c) ? "with every atom" : corners ? "as lines with carbon at the corners" : "with its atoms and bonds")}{(names.Count > 0 ? $"; lit and named: {string.Join(", ", names)}" : "")}.";
    }

    public override IEnumerable<string?> Words(Chemistry c) => c.Groups;

    /// <summary>The formulae of its molecules, and of what comes of them: the voice knows them then.</summary>
    internal static IEnumerable<string> Species(Chemistry c)
    {
        if (c.Structure is null || MolGraph.Problem(c.Structure) is not null) return Array.Empty<string>();
        var g = MolGraph.Parse(c.Structure);
        var all = new List<MolGraph> { g };
        if (Mechanism(c)) all.AddRange(Run(c, g).Steps.Select(s => s.After));
        return all.SelectMany(m => m.Atoms.Select(a => a.Part).Distinct().Select(p => m.Formula(p))).Where(f => ChemicalFormula.Try(f) is not null).Distinct().ToList();
    }

    // ------------------------------------------------------------------------------------------------ the picture

    private static (double W, double H) Room(bool tall, bool two) => two ? tall ? (810, 330) : (700, 470) : tall ? (780, 720) : (1240, 560);

    /// <summary>The picture in the turn and order that fit best, and how long a bond is then.</summary>
    private static (MolPicture Picture, double Scale) Fit(MolGraph g, bool all, (double W, double H) room, bool two, bool tall)
    {
        double most = two ? 120 : all ? 130 : 160;
        double Scale(MolPicture p) => Math.Min(most, Math.Min(room.W / (p.Size.R - p.Size.L), room.H / (p.Size.B - p.Size.T)));
        int parts = g.Atoms.Select(a => a.Part).Distinct().Count();
        double gap = two ? 1.1 : 1;
        var best = new MolPicture(g, all, gap);
        double scale = Scale(best);
        var others = parts > 1 ? (two ? Array.Empty<Func<MolPicture>>() : new Func<MolPicture>[] { () => new(g, all, gap, 0, true) }) : MolLayout.Turns(g, g.Atoms[0].Part, tall).Skip(1).Select(t => (Func<MolPicture>)(() => new(g, all, gap, t))).ToArray();
        int chosen = -1;
        for (int k = 0; k < others.Length; k++)
            if (Scale(others[k]()) is var s && s > scale * (chosen < 0 ? 1.1 : 1.02)) (scale, chosen) = (s, k);
        // The atoms' places belong to the graph: the best one is made last.
        return (chosen < 0 ? new MolPicture(g, all, gap) : others[chosen](), scale);
    }

    private static readonly string[] Inks = { "info", "orange", "violet", "teal", "pink", "good" };

    public override ScenePlan Plan(Chemistry c, PlanInput input) => Mechanism(c) ? Moving(c, input) : Still(c, input);

    private static ScenePlan Still(Chemistry c, PlanInput input)
    {
        bool tall = input.Tall, all = AllAtoms(c);
        var sheet = tall ? new FigureSheet(900, 1100) : new FigureSheet();
        var g = Graph(c);
        var (lit, _) = Lights(c, g);
        double cx = sheet.Width / 2, cy = tall ? 440 : 330;
        var (picture, scale) = Fit(g, all, Room(tall, false), false, tall);
        var at = Times(c, input, Math.Max(1, lit.Count), 1);
        double draw = Math.Clamp(g.Bonds.Count * 0.16, 0.5, 2.4), start = lit.Count == 0 ? at[0] : Math.Min(0.6, at[0]);
        // Patches first: they lie under the lines.
        var patches = lit.Select((l, k) =>
        {
            string ink = Inks[k % Inks.Length];
            var (data, ring) = picture.Patch(l.Atoms, cx, cy, scale);
            var f = sheet.Lines(data, ink + "-soft", ring ? ink + "-soft" : "none", (ring ? 0.42 : 0.68) * scale);
            f.Show(at[k], "fade", 0.5);
            if (k + 1 < lit.Count) f.Fade(at[k + 1], 0.5);
            return f;
        }).ToList();
        var drawn = picture.Draw(sheet, cx, cy, scale);
        foreach (var b in drawn.Bonds) b.Show(start, "draw", draw);
        for (int k = 0; k < drawn.Letters.Count; k++) drawn.Letters[k].Show(start + 0.2 + draw * 0.8 * k / drawn.Letters.Count, "fade", 0.3);
        // The names: each beside its group, where nothing else is.
        var taken = new List<MolPicture.Rect>();
        double size = tall ? 30 : 32;
        for (int k = 0; k < lit.Count; k++)
        {
            if (lit[k].Name is not { } name) continue;
            var (x, y, x2, y2) = Beside(sheet, picture, lit[k].Atoms, name, size, cx, cy, scale, taken, tall ? 860 : 640);
            if (Math.Abs(x2 - x) + Math.Abs(y2 - y) > 1 && x2 != 0) sheet.Line(x, y, x2, y2, Inks[k % Inks.Length], 2.5).Show(at[k] + 0.2);
            var (l, t, r, b) = (taken[^1].L, taken[^1].T, taken[^1].R, taken[^1].B);
            sheet.Label((l + r) / 2, (t + b) / 2, r - l, name, size, Inks[k % Inks.Length], "center", "semibold").Show(at[k] + 0.2);
        }
        string title = Title(c), formula = MolGraph.GroupName(c.Structure!) is { } group && !Whole(g) ? MolGraph.Groups.First(x => x.Name == group).Written : Whole(g) ? string.Join("  ", g.Atoms.Select(a => a.Part).Distinct().Select(p => ChemicalFormula.Parse(g.Formula(p)).Marked)) : "";
        double foot = tall ? 930 : 690, big = tall ? 38 : 40;
        string line = title.Length > 0 && formula.Length > 0 ? $"{Plain(title)}   {formula}" : title.Length > 0 ? Plain(title) : formula;
        Words(sheet, cx, foot, sheet.Width - 60, line, Math.Min(big, (sheet.Width - 70) / Math.Max(1, ChemText.Width(line, 1)))).Show(start + draw * 0.6);
        Figure? note = null;
        for (int k = 0; k < Math.Max(lit.Count, c.Steps.Count); k++)
        {
            string text = Note(c, k) is { } own ? Marked(own) == own ? Plain(own) : Marked(own) : lit.ElementAtOrDefault(k).Line ?? "";
            if (note is null) { if (text.Length == 0) continue; note = Words(sheet, cx, foot + (tall ? 76 : 66), sheet.Width - 80, text, 28, "ink", "center", "regular", tall ? 2 : 1); note.Show(at[k] + 0.2); }
            else note.Say(at[k] + 0.1, text);
        }
        return new FigurePlan(sheet) { Steps = at, End = Math.Max(at[^1] + 1.4, start + draw + 0.8) };
    }

    /// <summary>A free place for the name of a group; it is added to <paramref name="taken"/>. The line from it to the group is given back, all 0 when they stand together.</summary>
    private static (double X, double Y, double X2, double Y2) Beside(FigureSheet sheet, MolPicture picture, IReadOnlyList<int> atoms, string name, double size, double cx, double cy, double scale, List<MolPicture.Rect> taken, double foot)
    {
        var g = picture.Graph;
        double w = ChemText.Width(name, size) + 14, h = size * 1.3;
        var points = atoms.Select(i => picture.On(g.Atoms[i].X, g.Atoms[i].Y, cx, cy, scale)).ToList();
        var boxes = picture.Looks.SelectMany(l => l.Boxes).Select(b => { var (l, t) = picture.On(b.L, b.T, cx, cy, scale); var (r, u) = picture.On(b.R, b.B, cx, cy, scale); return new MolPicture.Rect(l, t, r, u).Wider(0.2 * scale); }).ToList();
        var lines = g.Bonds.Select(b => (picture.On(g.Atoms[b.A].X, g.Atoms[b.A].Y, cx, cy, scale), picture.On(g.Atoms[b.B].X, g.Atoms[b.B].Y, cx, cy, scale))).ToList();
        bool Hits(MolPicture.Rect r, (double X, double Y) p, (double X, double Y) q)
        {
            for (int k = 0; k <= 12; k++) { double x = p.X + (q.X - p.X) * k / 12, y = p.Y + (q.Y - p.Y) * k / 12; if (x > r.L && x < r.R && y > r.T && y < r.B) return true; }
            return false;
        }
        (double Cost, double X, double Y, double FX, double FY) best = (double.MaxValue, sheet.Width / 2, foot - h, 0, 0);
        foreach (var (px, py) in points)
            for (int d = 0; d < 24; d++)
                for (double far = 0.6 * scale; far < 5 * scale; far += 0.2 * scale)
                {
                    double ux = Math.Cos(d * Math.PI / 12), uy = -Math.Sin(d * Math.PI / 12);
                    // The nearest edge of the words is that far from the atom.
                    double x = px + ux * (far + w / 2 * Math.Abs(ux)), y = py + uy * (far + h / 2 * Math.Abs(uy));
                    var r = new MolPicture.Rect(x - w / 2, y - h / 2, x + w / 2, y + h / 2);
                    if (r.L < 20 || r.R > sheet.Width - 20 || r.T < 14 || r.B > foot) continue;
                    if (boxes.Any(b => b.On(r)) || taken.Any(b => b.On(r)) || lines.Any(l => Hits(r.Wider(12), l.Item1, l.Item2))) continue;
                    // Away from the middle of the molecule reads best.
                    double outward = ((x - cx) * ux + (y - cy) * uy) / Math.Max(1, Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)));
                    double cross = lines.Count(l => MolLayout.Cross(px + ux * 0.4 * scale, py + uy * 0.4 * scale, x, y, l.Item1.X, l.Item1.Y, l.Item2.X, l.Item2.Y));
                    double cost = far / scale + (1 - outward) * 0.35 + cross * 3;
                    if (cost < best.Cost) best = (cost, x, y, px, py);
                    break;
                }
        taken.Add(new(best.X - w / 2, best.Y - h / 2, best.X + w / 2, best.Y + h / 2));
        double dx = best.X - best.FX, dy = best.Y - best.FY, l2 = Math.Sqrt(dx * dx + dy * dy);
        // From the edge of the patch to the edge of the words, when there is a gap worth a line.
        double from = 0.4 * scale;
        while (from < l2 && boxes.Any(b => b.On(new(best.FX + dx / l2 * from - 1, best.FY + dy / l2 * from - 1, best.FX + dx / l2 * from + 1, best.FY + dy / l2 * from + 1)))) from += 4;
        double to = l2 - Math.Min(Math.Abs(dx) < 1 ? double.MaxValue : w / 2 * l2 / Math.Abs(dx), Math.Abs(dy) < 1 ? double.MaxValue : h / 2 * l2 / Math.Abs(dy)) - 6;
        return to - from < 40 ? (0, 0, 0, 0) : (best.FX + dx / l2 * from, best.FY + dy / l2 * from, best.FX + dx / l2 * to, best.FY + dy / l2 * to);
    }

    // ------------------------------------------------------------------------------------------------ mechanisms

    private static ScenePlan Moving(Chemistry c, PlanInput input)
    {
        bool tall = input.Tall, all = AllAtoms(c);
        var sheet = tall ? new FigureSheet(900, 1130) : new FigureSheet();
        var (steps, _) = Run(c, Graph(c));
        var room = Room(tall, true);
        var states = steps.Select(s => s.Before).Append(steps[^1].After).Select(m => Fit(m, all, room, true, tall)).ToList();
        double scale = states.Min(s => s.Scale);
        (double X, double Y) first = tall ? (450, 225) : (380, 320), second = tall ? (450, 690) : (1220, 320);
        double takes = steps.Max(s => s.Moves.Count) * 1.1 + 2.2;
        var at = Times(c, input, steps.Count, takes);
        MolPicture.Drawn? now = null;
        Figure? note = null;
        var before = new List<Figure>();
        for (int k = 0; k < steps.Count; k++)
        {
            var picture = states[k].Picture;
            // The step before leaves; what came of it goes to its place.
            double go = at[k];
            if (k == 0)
            {
                now = picture.Draw(sheet, first.X, first.Y, scale);
                foreach (var f in now.All) f.Show(Math.Min(0.6, at[0]), "fade", 0.5);
            }
            else
            {
                foreach (var f in before) f.Hide(go, 0.3);
                before.Clear();
                foreach (var f in now!.All) f.Move(go + 0.2, f.X + first.X - second.X, f.Y + first.Y - second.Y, 0.7);
                go += 1.1;
            }
            before.AddRange(now.All);
            // One arrow after the other, as by a pen.
            var used = new List<(double X, double Y)[]>();
            for (int a = 0; a < steps[k].Moves.Count; a++)
            {
                double t = go + a * 1.1;
                foreach (var f in Curly(sheet, picture, steps[k].Moves[a], first.X, first.Y, scale, used, t)) before.Add(f);
            }
            double then = go + steps[k].Moves.Count * 1.1 + 0.3;
            var way = tall ? sheet.Lines("M450,418 L450,488 M438,472 L450,488 L462,472", "soft", "none", 5) : sheet.Lines("M760,320 L840,320 M822,307 L840,320 L822,333", "soft", "none", 5);
            way.Show(then, "draw", 0.4);
            if (k + 1 < steps.Count) way.Hide(at[k + 1], 0.3);
            now = states[k + 1].Picture.Draw(sheet, second.X, second.Y, scale);
            foreach (var f in now.All) f.Show(then + 0.35, "fade", 0.5);
            string text = Note(c, k) is { } own ? Marked(own) == own ? Plain(own) : Marked(own) : Lines(steps[k].Line, tall ? 30 : 31, sheet.Width - 80);
            if (note is null) { note = sheet.Label(sheet.Width / 2, tall ? 990 : 710, sheet.Width - 80, text, tall ? 30 : 31, "ink", "center", "regular", tall ? 3 : 2); note.Marks = true; note.Show(at[k]); }
            else note.Say(at[k], text);
        }
        if (Title(c) is { Length: > 0 } title) Words(sheet, sheet.Width / 2, tall ? 1085 : 785, sheet.Width - 60, Plain(title), 28, "soft").Show(0.6);
        return new FigurePlan(sheet) { Steps = at, End = at[^1] + (steps.Count > 1 ? 1.1 : 0) + steps[^1].Moves.Count * 1.1 + 1.8 };
    }

    /// <summary>A curly arrow with the lone pair it starts from; it takes the way on which it crosses least.</summary>
    internal static IEnumerable<Figure> Curly(FigureSheet sheet, MolPicture picture, MolGraph.Move move, double cx, double cy, double scale, List<(double X, double Y)[]> used, double t)
    {
        var (path, dots) = Curve(picture, move, used);
        used.Add(path);
        const string ink = "accent";
        var made = new List<Figure>();
        double r = Math.Max(4.5, 0.045 * scale);
        foreach (var (x, y) in dots)
        {
            var (sx, sy) = picture.On(x, y, cx, cy, scale);
            var dot = sheet.Box(sx, sy, r * 2, r * 2, "", ink, "none");
            dot.Shape = "circle";
            made.Add(dot.Show(t, "pop", 0.3));
        }
        (double X, double Y) S((double X, double Y) p) => picture.On(p.X, p.Y, cx, cy, scale);
        var (a, b, c, d) = (S(path[0]), S(path[1]), S(path[2]), S(path[3]));
        double hx = d.X - c.X, hy = d.Y - c.Y, l = Math.Max(1e-6, Math.Sqrt(hx * hx + hy * hy)), size = Math.Max(15, 0.17 * scale);
        (hx, hy) = (hx / l, hy / l);
        // The line ends inside its head, so that the point stays sharp.
        (double X, double Y) back = (d.X - hx * size * 0.7, d.Y - hy * size * 0.7);
        var line = sheet.Lines(FormattableString.Invariant($"M{a.X:0.##},{a.Y:0.##} C{b.X:0.##},{b.Y:0.##} {c.X:0.##},{c.Y:0.##} {back.X:0.##},{back.Y:0.##}"), ink, "none", 4.5);
        made.Add(line.Show(t + 0.2, "draw", 0.7));
        var head = sheet.Lines(FormattableString.Invariant($"M{d.X:0.##},{d.Y:0.##} L{d.X - hx * size - hy * size * 0.42:0.##},{d.Y - hy * size + hx * size * 0.42:0.##} L{d.X - hx * size + hy * size * 0.42:0.##},{d.Y - hy * size - hx * size * 0.42:0.##} Z"), ink, ink, 1.5);
        made.Add(head.Show(t + 0.8, "fade", 0.15));
        return made;
    }

    /// <summary>The four points of an arrow's curve and the dots of the lone pair, in bonds.</summary>
    internal static ((double X, double Y)[] Path, (double X, double Y)[] Dots) Curve(MolPicture picture, MolGraph.Move move, IReadOnlyList<(double X, double Y)[]> used)
    {
        var g = picture.Graph;
        (double X, double Y) A(int i) => (g.Atoms[i].X, g.Atoms[i].Y);
        (double X, double Y) Middle(int a, int b) => ((A(a).X + A(b).X) / 2, (A(a).Y + A(b).Y) / 2);
        // Where it goes: to an atom, or to the middle of a bond that is there.
        bool toBond = move.ToB is { } d0 && g.Between(move.ToA, d0) is not null;
        int target = move.ToB is { } d1 && !toBond ? d1 : move.ToA;
        var aim = toBond ? Middle(move.ToA, move.ToB!.Value) : A(target);
        var dots = Array.Empty<(double, double)>();
        var starts = new List<((double X, double Y) P, (double, double)[] Dots, double Cost)>();
        if (move.FromB is { } from)
        {
            // From the side of a bond.
            var m = Middle(move.FromA, from);
            var (p, q) = (A(move.FromA), A(from));
            double l = Math.Sqrt(Math.Pow(q.X - p.X, 2) + Math.Pow(q.Y - p.Y, 2)), nx = -(q.Y - p.Y) / l, ny = (q.X - p.X) / l, off = g.Between(move.FromA, from)!.Order > 1 ? 0.17 : 0.09;
            foreach (int s in new[] { 1, -1 }) starts.Add(((m.X + nx * off * s, m.Y + ny * off * s), dots, 0));
        }
        else
        {
            // From a lone pair: two dots where the atom has room for them, on the side that looks to the target.
            int i = move.FromA;
            var bonds = picture.Directions(i);
            var a = A(i);
            double way = Math.Atan2(a.Y - aim.Y, aim.X - a.X) * 180 / Math.PI;
            for (int k = 0; k < 12; k++)
            {
                double deg = k * 30, free = bonds.Count == 0 ? 180 : bonds.Min(b => MolPicture.Apart(b, deg));
                if (free < 45) continue;
                double ux = Math.Cos(deg * Math.PI / 180), uy = -Math.Sin(deg * Math.PI / 180);
                double r = picture.Cut(i, ux, uy) + 0.03;
                (double X, double Y) mid = (a.X + ux * r, a.Y + uy * r);
                // Not on the hydrogens or the charge.
                if (picture.Looks[i].Boxes.Skip(1).Any(b => b.Wider(0.05).On(new(mid.X - 0.06, mid.Y - 0.06, mid.X + 0.06, mid.Y + 0.06))) || r > 0.45) continue;
                (double, double)[] pair = { (mid.X - uy * 0.075, mid.Y + ux * 0.075), (mid.X + uy * 0.075, mid.Y - ux * 0.075) };
                starts.Add(((mid.X + ux * 0.09, mid.Y + uy * 0.09), pair, MolPicture.Apart(deg, way) / 90));
            }
            if (starts.Count == 0) starts.Add((a, dots, 0));
        }
        var boxes = picture.Looks.SelectMany((l, i) => l.Boxes.Select(b => (i, b))).ToList();
        double best = double.MaxValue;
        (double X, double Y)[] path = { starts[0].P, starts[0].P, aim, aim };
        foreach (var (p, pair, extra) in starts)
        {
            double dx = aim.X - p.X, dy = aim.Y - p.Y, dist = Math.Max(0.2, Math.Sqrt(dx * dx + dy * dy)), nx = -dy / dist, ny = dx / dist;
            foreach (double h in new[] { 0.35, 0.5, 0.65, 0.85, 1.1 })
                foreach (int s in new[] { 1, -1 })
                    foreach (double lean in new[] { 0.0, 0.2, -0.2 })
                    {
                        double bulge = s * (h + 0.12 * dist);
                        (double X, double Y) b = (p.X + dx * (0.2 + lean) + nx * bulge, p.Y + dy * (0.2 + lean) + ny * bulge), c = (p.X + dx * (0.8 + lean) + nx * bulge, p.Y + dy * (0.8 + lean) + ny * bulge);
                        // It stops before what it goes to.
                        double ex = c.X - aim.X, ey = c.Y - aim.Y, el = Math.Max(1e-6, Math.Sqrt(ex * ex + ey * ey));
                        double stop = toBond ? (g.Between(move.ToA, move.ToB!.Value)!.Order > 1 ? 0.2 : 0.12) : Math.Max(0.1, picture.Cut(target, ex / el, ey / el) + 0.02);
                        (double X, double Y) e = (aim.X + ex / el * stop, aim.Y + ey / el * stop);
                        double cost = h * 0.5 + extra + Math.Abs(lean) * 0.2 + (c.Y > aim.Y + 0.05 && b.Y > p.Y + 0.05 ? 0.15 : 0);
                        (double X, double Y) was = p;
                        for (int k = 1; k <= 24; k++)
                        {
                            double u = k / 24.0, v = 1 - u;
                            (double X, double Y) q = (v * v * v * p.X + 3 * v * v * u * b.X + 3 * v * u * u * c.X + u * u * u * e.X, v * v * v * p.Y + 3 * v * v * u * b.Y + 3 * v * u * u * c.Y + u * u * u * e.Y);
                            foreach (var (_, box) in boxes) if (q.X > box.L - 0.03 && q.X < box.R + 0.03 && q.Y > box.T - 0.03 && q.Y < box.B + 0.03) cost += 0.5;
                            if (k is > 1 and < 24) foreach (var bond in g.Bonds) if (MolLayout.Cross(was.X, was.Y, q.X, q.Y, A(bond.A).X, A(bond.A).Y, A(bond.B).X, A(bond.B).Y)) cost += 1.2;
                            foreach (var o in used)
                                for (int m = 0; m <= 12; m++)
                                {
                                    double u2 = m / 12.0, v2 = 1 - u2;
                                    double ox = v2 * v2 * v2 * o[0].X + 3 * v2 * v2 * u2 * o[1].X + 3 * v2 * u2 * u2 * o[2].X + u2 * u2 * u2 * o[3].X, oy = v2 * v2 * v2 * o[0].Y + 3 * v2 * v2 * u2 * o[1].Y + 3 * v2 * u2 * u2 * o[2].Y + u2 * u2 * u2 * o[3].Y;
                                    if (Math.Abs(ox - q.X) + Math.Abs(oy - q.Y) < 0.13) cost += 0.4;
                                }
                            was = q;
                        }
                        if (cost < best) (best, path, dots) = (cost, new[] { p, b, c, e }, pair);
                    }
        }
        return (path, dots);
    }
}
