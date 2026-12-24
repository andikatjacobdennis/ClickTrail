using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>A crystal: atoms at places that repeat, cell by cell.</summary>
public sealed class SolidLattice
{
    /// <summary>How the atoms lie: simple, body, face, diamond, salt, cesium or hexagonal.</summary>
    public string? Cell { get; set; }
    /// <summary>How many cells in each direction: 2, or [3, 3, 1].</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double>? Cells { get; set; }
    /// <summary>What the kinds of atoms are called: ["Na⁺", "Cl⁻"].</summary>
    public List<string> Names { get; set; } = new();
    /// <summary>The colours of the kinds of atoms, in the order of their names.</summary>
    public List<string> Colors { get; set; } = new();
    /// <summary>"small": balls at their places (the usual); "touching": as large as they are, one against the next.</summary>
    public string? Balls { get; set; }
    /// <summary>Sticks between the nearest neighbours.</summary>
    public bool? Bonds { get; set; }
}

/// <summary>Where the atoms of a crystal lie, and what follows from that.</summary>
internal static class SolidLattices
{
    public static readonly IReadOnlyList<string> Kinds = new[] { "simple", "body", "face", "diamond", "salt", "cesium", "hexagonal" };

    /// <summary>How high a cell of balls packed in sixes is, for an edge of 1.</summary>
    public static readonly double Tall = Math.Sqrt(8.0 / 3);

    private static readonly V3[] FacePlaces = { V3.Zero, new(0, 0.5, 0.5), new(0.5, 0, 0.5), new(0.5, 0.5, 0) };

    private static IEnumerable<(V3 At, int Kind)> In(string cell) => cell switch
    {
        "simple" => new[] { (V3.Zero, 0) },
        "body" => new[] { (V3.Zero, 0), (new V3(0.5, 0.5, 0.5), 0) },
        "face" => FacePlaces.Select(p => (p, 0)),
        "diamond" => FacePlaces.Select(p => (p, 0)).Concat(FacePlaces.Select(p => (p + new V3(0.25, 0.25, 0.25), 0))),
        // The first name is the one that is given first in a formula: the metal.
        "salt" => FacePlaces.Select(p => (p, 1)).Concat(FacePlaces.Select(p => (p + new V3(0.5, 0, 0), 0))),
        _ => new[] { (V3.Zero, 1), (new V3(0.5, 0.5, 0.5), 0) },
    };

    /// <summary>All atoms in and on the cells; the edge of a cell is 1.</summary>
    public static IReadOnlyList<(V3 At, int Kind)> Atoms(string cell, int nx, int ny, int nz)
    {
        var made = new List<(V3, int)>();
        if (cell == "hexagonal")
        {
            // Layers in sixes; every second one lies in the hollows of the one before.
            for (int level = 0; level <= 2 * nz; level++)
                for (int i = -nx - 1; i <= nx + 1; i++)
                    for (int j = -nx - 1; j <= nx + 1; j++)
                    {
                        double a = i + (level % 2) / 3.0, b = j + (level % 2) / 3.0;
                        V3 p = new(a + b / 2, b * Math.Sqrt(3) / 2, level * Tall / 2);
                        double far = Enumerable.Range(0, 3).Max(k => Math.Abs(p.X * Math.Cos((30 + 60 * k) * Math.PI / 180) + p.Y * Math.Sin((30 + 60 * k) * Math.PI / 180)));
                        if (far <= nx * Math.Sqrt(3) / 2 + 1e-9) made.Add((p, 0));
                    }
            return made;
        }
        var places = In(cell).ToList();
        for (int i = 0; i <= nx; i++) for (int j = 0; j <= ny; j++) for (int k = 0; k <= nz; k++)
            foreach (var (at, kind) in places)
            {
                double Wrapped(double v) => v >= 1 - 1e-9 ? v - 1 : v;
                V3 p = new(i + Wrapped(at.X), j + Wrapped(at.Y), k + Wrapped(at.Z));
                if (p.X <= nx + 1e-9 && p.Y <= ny + 1e-9 && p.Z <= nz + 1e-9) made.Add((p, kind));
            }
        return made;
    }

    /// <summary>How many atoms of a kind belong to one cell: what lies on its sides is shared with the cells beside it.</summary>
    public static double InCell(string cell, int kind = 0)
    {
        if (cell == "hexagonal")
            return Atoms(cell, 1, 1, 1).Sum(a =>
            {
                bool end = a.At.Z < 1e-9 || a.At.Z > Tall - 1e-9, rim = Math.Sqrt(a.At.X * a.At.X + a.At.Y * a.At.Y) > 1 - 1e-9;
                return (end ? 0.5 : 1) * (rim ? 1 / 3.0 : 1);
            });
        static double Share(double v) => v < 1e-9 || v > 1 - 1e-9 ? 0.5 : 1;
        return Atoms(cell, 1, 1, 1).Where(a => a.Kind == kind).Sum(a => Share(a.At.X) * Share(a.At.Y) * Share(a.At.Z));
    }

    /// <summary>From an atom to its nearest neighbour.</summary>
    public static double Near(string cell) => cell switch { "body" or "cesium" => Math.Sqrt(3) / 2, "face" => Math.Sqrt(0.5), "diamond" => Math.Sqrt(3) / 4, "salt" => 0.5, _ => 1 };

    /// <summary>How large the balls of a kind are when they touch.</summary>
    public static double Radius(string cell, int kind) => cell switch
    {
        // Two sizes, as they are in the crystal itself: sodium and chlorine, caesium and chlorine.
        "salt" => Near(cell) * (kind == 0 ? 1.02 : 1.81) / (1.02 + 1.81), "cesium" => Near(cell) * (kind == 0 ? 1.74 : 1.81) / (1.74 + 1.81), _ => Near(cell) / 2,
    };

    /// <summary>The edges of one cell, its lowest corner at zero.</summary>
    public static IReadOnlyList<(V3 A, V3 B)> Edges(string cell)
    {
        var made = new List<(V3, V3)>();
        if (cell == "hexagonal")
        {
            V3 At(int k, double z) => new(Math.Cos(k * Math.PI / 3), Math.Sin(k * Math.PI / 3), z);
            for (int k = 0; k < 6; k++) { made.Add((At(k, 0), At(k + 1, 0))); made.Add((At(k, Tall), At(k + 1, Tall))); made.Add((At(k, 0), At(k, Tall))); }
            return made;
        }
        for (int k = 0; k < 3; k++) for (int c = 0; c < 4; c++) { var a = V3.Zero.With((k + 1) % 3, c & 1).With((k + 2) % 3, c >> 1); made.Add((a, a.With(k, 1))); }
        return made;
    }
}

/// <summary>A crystal that is built up layer by layer.</summary>
internal sealed class SolidLatticeView : SolidView
{
    private readonly NumberTrack _layers = new(0);
    private int _levels;

    public static (int X, int Y, int Z) Cells(SolidLattice l)
    {
        int One(int k) => l.Cells is { Count: > 0 } c ? Math.Clamp((int)Math.Round(k < c.Count ? c[k] : c.Count == 1 ? c[0] : 1), 1, 8) : 1;
        return (One(0), One(1), One(2));
    }

    public override void Build(SolidStage stage)
    {
        var l = stage.Solid.Lattice!;
        string cell = (l.Cell ?? "simple").Trim().ToLowerInvariant();
        if (!SolidLattices.Kinds.Contains(cell)) return;
        var (nx, ny, nz) = Cells(l);
        bool six = cell == "hexagonal", touching = l.Balls?.Trim().ToLowerInvariant() == "touching";
        var atoms = SolidLattices.Atoms(cell, nx, ny, nz);
        double k = 3.4 / Math.Max(six ? 2 * nx : Math.Max(nx, ny), nz * (six ? SolidLattices.Tall : 1));
        V3 middle = six ? V3.Zero : new(nx / 2.0, ny / 2.0, 0);
        V3 Place(V3 p) => (p - middle) * k;
        var levels = atoms.Select(a => Math.Round(a.At.Z, 6)).Distinct().Order().ToList();
        _levels = levels.Count;
        var given = stage.Solid.Steps.Where(s => s.Layers is not null).ToList();
        _layers.First = given.Count == 0 ? _levels : Math.Clamp(given[0].Layers!.Value - 1, 0, _levels);
        stage.View = (six ? 12 : 26, six ? 17 : 15);

        // Its cells: thin lines all through it, and one of them drawn strongly.
        var thin = new List<SolidLine>();
        bool bonds = l.Bonds ?? cell is "diamond" or "salt";
        var edges = SolidLattices.Edges(cell);
        if (six)
        {
            for (int side = 1; side <= 1; side++)
                for (int z = 0; z < nz; z++)
                    foreach (var (a, b) in edges) { V3 up = new(0, 0, z * SolidLattices.Tall); V3 Out(V3 p) => new(p.X * nx, p.Y * nx, p.Z); thin.Add(new SolidLine(new[] { Place(Out(a) + up), Place(Out(b) + up) }, stage.LabelInk, 2.2) { Hidden = true, Opacity = 0.8 }); }
        }
        else
            foreach (var (n1, n2, axis) in new[] { (ny, nz, 0), (nx, nz, 1), (nx, ny, 2) })
                for (int i = 0; i <= n1; i++)
                    for (int j = 0; j <= n2; j++)
                    {
                        V3 a = axis == 0 ? new(0, i, j) : axis == 1 ? new(i, 0, j) : new(i, j, 0), b = a.With(axis, axis == 0 ? nx : axis == 1 ? ny : nz);
                        thin.Add(new SolidLine(new[] { Place(a), Place(b) }, stage.LabelInk, nx * ny * nz == 1 ? 2.4 : 1.7) { Hidden = true, Opacity = nx * ny * nz == 1 ? 0.9 : 0.55 });
                    }
        var grid = new SolidLocal(Array.Empty<SolidPart>(), thin);
        stage.Things.Add(new SolidThing { Name = nx * ny * nz == 1 ? "cell" : "lines", Said = "cell", Grows = false, Quiets = false, Local = _ => grid });
        if (nx * ny * nz > 1)
        {
            V3 corner = six ? V3.Zero : new(nx - 1, 0, 0);
            var strong = new SolidLocal(Array.Empty<SolidPart>(), edges.Select(e => new SolidLine(new[] { Place(e.A + corner), Place(e.B + corner) }, "accent", 5) { Hidden = true }).ToList());
            stage.Things.Add(new SolidThing { Name = "cell", Said = "cell", Grows = false, Quiets = false, Local = _ => strong });
        }

        double Share(V3 p, double t) => Math.Clamp(_layers.At(t) - levels.IndexOf(Math.Round(p.Z, 6)), 0, 1);
        int round = atoms.Count > 260 ? 24 : atoms.Count > 70 ? 40 : 72;
        if (bonds)
        {
            double near = SolidLattices.Near(cell);
            var pairs = new List<(V3 A, V3 B)>();
            for (int i = 0; i < atoms.Count; i++) for (int j = i + 1; j < atoms.Count; j++) if ((atoms[i].At - atoms[j].At).Length < near * 1.01) pairs.Add((atoms[i].At, atoms[j].At));
            var sticks = pairs.Select(p => (p.A, p.B, Part: SolidShapesView.Stick(Place(p.A), Place(p.B), k * near * 0.045, 12) with { Color = ("#A3AEBB", "#A3AEBB", 1), Lines = 0 })).ToList();
            var all = new SolidLocal(sticks.Select(s => s.Part).ToList(), Array.Empty<SolidLine>());
            stage.Things.Add(new SolidThing
            {
                Name = "bonds", Said = "bonds", Grows = false, Alive = given.Count > 0,
                Local = t => _layers.At(t) >= _levels ? all : new(sticks.Where(s => Share(s.A, t) >= 1 && Share(s.B, t) >= 1).Select(s => s.Part).ToList(), Array.Empty<SolidLine>()),
            });
        }
        int kinds = atoms.Max(a => a.Kind) + 1;
        string[] usual = cell == "salt" ? new[] { "Na⁺", "Cl⁻" } : cell == "cesium" ? new[] { "Cs⁺", "Cl⁻" } : Array.Empty<string>();
        var those = new List<SolidThing>();
        for (int kind = 0; kind < kinds; kind++)
        {
            string name = kind < l.Names.Count ? l.Names[kind] : kind < usual.Length ? usual[kind] : kinds > 1 ? $"atoms {kind + 1}" : "atoms";
            double r = SolidLattices.Radius(cell, kind) * k * (touching ? 1 : kinds > 1 ? 0.5 : 0.36);
            var mine = atoms.Where(a => a.Kind == kind).Select(a => a.At).ToList();
            var ball = SolidShapes.Ball(round);
            SolidPart One(V3 p, double share)
            {
                double size = r * Ease.Out.At(Math.Min(1, share * 1.8));
                return new(ball, Placing.Moved(Place(p) + V3.Up * ((1 - Ease.Out.At(share)) * k * 0.2)).After(Placing.Sized(size, size, size))) { Color = ("own", "own", 1), Lines = 0, Material = SolidMaterial.Plain with { Rough = 0.42, Coat = 0.35 } };
            }
            var whole = new SolidLocal(mine.Select(p => One(p, 1)).ToList(), Array.Empty<SolidLine>());
            var thing = new SolidThing
            {
                Name = name, Said = "atoms", Grows = false, Alive = given.Count > 0, Colour = new WordTrack(kind < l.Colors.Count ? l.Colors[kind] : cell is "salt" or "cesium" ? kind == 0 ? "#8E6BC9" : "#5DB35C" : $"c{kind + 1}"),
                Local = t => _layers.At(t) >= _levels ? whole : new(mine.Select(p => (P: p, Share: Share(p, t))).Where(p => p.Share > 0.01).Select(p => One(p.P, p.Share)).ToList(), Array.Empty<SolidLine>()),
                Reach = _ => mine.SelectMany(p => new[] { V3.Right, -V3.Right, V3.Away, -V3.Away, V3.Up, -V3.Up }.Select(d => Place(p) + d * r)),
            };
            stage.Things.Add(thing);
            those.Add(thing);
            if (kind >= l.Names.Count && kind >= usual.Length) continue;
            // It points at one that is well seen: on the right, in front; the one kind high up, the other lower down.
            var shown = mine.MaxBy(p => p.X * 1.0 - p.Y * 0.8 + (kind == 0 ? 0.55 : -0.55) * p.Z + (kind == 0 && _layers.First < _levels ? -9 * p.Z : 0));
            V3 at = Place(shown) + new V3(0.62, -0.62, 0.35).Unit * r;
            stage.Tags.Add(new SolidTag { Name = name, Text = name, Thing = thing, Side = stage.Tall ? null : "right", Inside = true, Ink = stage.LabelInk, Place = _ => at, Middle = _ => V3.Zero, First = Share(shown, 0) >= 1 });
            if (Share(shown, 0) < 1) _waits.Add((stage.Tags[^1], levels.IndexOf(Math.Round(shown.Z, 6)) + 1));
        }
        if (kinds > 1) stage.Groups["atoms"] = those;
    }

    private readonly List<(SolidTag Tag, int Layer)> _waits = new();

    public override double Takes(SolidStage stage, SolidStep step) => step.Layers is null ? 0 : step.Seconds ?? 1.2;

    public override void Do(SolidStage stage, SolidStep step, double t, double seconds, Ease ease)
    {
        if (step.Layers is not { } to || _levels == 0) return;
        if (to < 0 || to > _levels) { stage.Wrong.Add($"step {stage.Times.ToList().IndexOf(t) + 1}: this crystal has {_levels} layers: \"layers\" goes from 0 to {_levels}."); return; }
        double takes = step.Seconds ?? 1.2;
        _layers.Set(t, to, takes, Ease.Line);
        foreach (var (tag, layer) in _waits) if (to >= layer && !tag.Switches.Any(s => s.On)) tag.Switches.Add((t + takes, true));
    }
}
