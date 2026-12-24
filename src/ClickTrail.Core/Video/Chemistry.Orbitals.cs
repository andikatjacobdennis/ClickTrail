using System.Globalization;

namespace ClickTrail.Core.Video;

public sealed partial class Chemistry
{
    /// <summary>An atom's or ion's orbital boxes, filled in order: "Fe", "Fe^2+".</summary>
    public string? Orbitals { get; set; }
}

/// <summary>Orbital boxes, filled from the lowest up: one electron in each box first, then pairs.</summary>
internal sealed class OrbitalsView : ChemistryView
{
    public override string Name => "orbitals";
    public override string Guide => """
        orbitals: "Fe" (or an ion, "Fe^2+"): the boxes 1s, 2s, 2p … are filled with up and down arrows, one kind of orbital with each step, single electrons
        first. Heavier atoms start from a noble gas. Where an atom is known to differ (chromium, copper and others), the electron moves in a step of its
        own; the electrons an ion has lost leave last.
        """.TrimEnd();
    public override bool In(Chemistry c) => c.Orbitals is not null;

    /// <summary>What happens in one step: a kind of orbital is filled, electrons move to where they really are, or an ion loses or takes some.</summary>
    internal sealed record Step(Subshell? Fills, IReadOnlyList<(Subshell From, Subshell To)> Moves, IReadOnlyList<Subshell> Leaves, IReadOnlyList<Subshell> Comes, IReadOnlyList<Subshell> After);

    internal static (ChemicalElement? Core, IReadOnlyList<Step> Steps) Work(ChemicalElement e, int charge)
    {
        var filled = PeriodicTable.Filled(e.Number);
        var real = PeriodicTable.Electrons(e);
        var core = e.Number <= 36 ? null : PeriodicTable.All.Last(g => g.Group == 18 && g.Number < e.Number);
        int skip = core is null ? 0 : PeriodicTable.Filled(core.Number).Count;
        var steps = new List<Step>();
        for (int k = skip; k < filled.Count; k++) steps.Add(new Step(filled[k], Array.Empty<(Subshell, Subshell)>(), Array.Empty<Subshell>(), Array.Empty<Subshell>(), filled.Take(k + 1).ToList()));
        List<Subshell> Taken(IReadOnlyList<Subshell> from, IReadOnlyList<Subshell> to) =>
            from.SelectMany(s => Enumerable.Repeat(s with { Electrons = 1 }, Math.Max(0, s.Electrons - to.FirstOrDefault(x => x.Shell == s.Shell && x.Kind == s.Kind).Electrons))).ToList();
        if (!filled.SequenceEqual(real))
            steps.Add(new Step(null, Taken(filled, real).Zip(Taken(real, filled)).ToList(), Array.Empty<Subshell>(), Array.Empty<Subshell>(), real));
        if (charge != 0)
        {
            var ion = PeriodicTable.Electrons(e, charge);
            steps.Add(new Step(null, Array.Empty<(Subshell, Subshell)>(), Taken(real, ion).OrderByDescending(s => s.Shell).ThenByDescending(s => s.Kind).ToList(), Taken(ion, real), ion));
        }
        return (core, steps);
    }

    private static string Says(ChemicalElement e, int charge, Step s)
    {
        static string N(int n) => ChemText.Count(n, "electron");
        if (s.Fills is { } f)
            return f.Kind == 0 ? $"{f.Name}: {N(f.Electrons)}{(f.Electrons == 2 ? ", with opposite spins" : "")}."
                : f.Electrons <= f.Boxes ? $"{f.Name}: {N(f.Electrons)}, {(f.Electrons == 1 ? "in the first box" : "each in a box of its own")}."
                : $"{f.Name}: one electron in each box first, then pairs: {N(f.Electrons)}{(f.Electrons == f.Boxes * 2 ? ", full" : "")}.";
        if (s.Moves.Count > 0)
        {
            var (from, to) = s.Moves[0];
            int now = s.After.First(x => x.Shell == to.Shell && x.Kind == to.Kind).Electrons;
            string why = now == to.Boxes && e.Symbol != "Gd" && e.Symbol != "Cm" ? $"{to.Name} is half full, which is lower in energy" : now == to.Boxes * 2 ? $"{to.Name} is full, which is lower in energy" : "the two levels lie very close, and this is what is measured";
            return $"{(s.Moves.Count == 1 ? "One electron moves" : ChemText.Count(s.Moves.Count, "electron") + " move")} from {from.Name} to {to.Name}: {why}.";
        }
        var lost = (s.Leaves.Count > 0 ? s.Leaves : s.Comes).GroupBy(x => x.Name).Select(g => (g.Key, Count: g.Count())).ToList();
        string ion = $"{e.Symbol}^{Charge(charge)}^";
        return s.Leaves.Count > 0 ? $"{ion}: {List(lost.Select((l, k) => $"{N(l.Count)} {(l.Count == 1 ? "leaves" : "leave")} {l.Key}{(k == 0 && lost.Count == 1 && l.Key[1] == 's' && s.After.Any(x => x.Shell < l.Key[0] - '0' && x.Kind == 2 && x.Electrons < 10) ? " first" : "")}").ToList())}."
            : $"{ion}: {List(lost.Select(l => $"{N(l.Count)} {(l.Count == 1 ? "comes" : "come")} into {l.Key}").ToList())}.";
    }

    public override IEnumerable<string> Problems(Chemistry c)
    {
        var (e, charge, wrong) = AtomView.Read(c.Orbitals, "orbitals");
        if (wrong is not null) { yield return wrong; yield break; }
        foreach (var more in TooMany(c, Work(e!, charge).Steps.Count)) yield return more;
    }

    public override string? Describe(Chemistry c)
    {
        var (e, charge, _) = AtomView.Read(c.Orbitals, "orbitals");
        return $"The orbital boxes of {(charge == 0 ? e!.Name.ToLowerInvariant() : ChemicalFormula.Parse(c.Orbitals!).Shown)}, filled from the lowest up with arrows for electrons: {PeriodicTable.Written(PeriodicTable.Electrons(e!, charge), e!.Number > 36)}.";
    }

    private const string Up = "M5,27 L5,2 M0.6,8.5 L5,1.5 L9.4,8.5", Down = "M5,1 L5,26 M0.6,19.5 L5,26.5 L9.4,19.5";

    public override ScenePlan Plan(Chemistry c, PlanInput input)
    {
        var (e, charge, _) = AtomView.Read(c.Orbitals, "orbitals");
        var (core, steps) = Work(e!, charge);
        var sheet = input.Tall ? new FigureSheet(900, 1130) : new FigureSheet();
        var at = Times(c, input, steps.Count, 1.7);
        // Every kind of orbital that is needed at any time, from the lowest up.
        var needed = PeriodicTable.Filling.Where(f => steps.Any(s => s.After.Any(x => x.Shell == f.Shell && x.Kind == f.Kind)) && (core is null || !PeriodicTable.Filled(core.Number).Any(x => x.Shell == f.Shell && x.Kind == f.Kind))).ToList();
        double box = input.Tall ? 56 : 58, bottom = input.Tall ? 850 : 610, top = input.Tall ? 170 : 96;
        double step = Math.Min(box + 40, (bottom - top - (core is null ? 0 : box + 20)) / Math.Max(1, needed.Count - 1));
        double X(int kind) => (input.Tall ? new[] { 170.0, 300.0, 440.0, 440.0 } : new[] { 230.0, 400.0, 670.0, 1040.0 })[kind];
        double first = core is null ? bottom : bottom - box - 34;
        if (needed.Count == 1) step = box + 20;
        double Y(int shell, int kind) => first - needed.IndexOf((shell, kind)) * step;
        // The arrow at the side: energy grows upwards.
        double axis = input.Tall ? 54 : 92, high = Math.Min(top, first - (needed.Count - 1) * step) - 20;
        sheet.Lines(FormattableString.Invariant($"M{axis},{bottom + 34} L{axis},{high} M{axis - 9},{high + 15} L{axis},{high} L{axis + 9},{high + 15}"), "soft", "none", 3);
        sheet.Label(axis - 40, high - 22, 200, "energy", 25, "soft", "left");
        Words(sheet, input.Tall ? 860 : 1560, input.Tall ? 60 : 50, input.Tall ? 700 : 900, $"{e!.Name}, {AtomView.Ion(e, charge)}: {ChemText.Count(e.Number - charge, "electron")}", 36, "ink", "right");
        if (core is not null)
            sheet.Area(X(0) - box / 2 - 60, bottom - box / 2 + 4, input.Tall ? 560 : 620, box - 4, $"[{core.Symbol}]  the {core.Number} electrons of {core.Name.ToLowerInvariant()}", "head", "none", "ink", 27);
        var boxes = new Dictionary<(int, int), List<(double X, double Y)>>();
        foreach (var (shell, kind) in needed)
        {
            double y = Y(shell, kind), x = X(kind);
            boxes[(shell, kind)] = new();
            var when = Enumerable.Range(0, steps.Count).First(k => steps[k].After.Any(s => s.Shell == shell && s.Kind == kind));
            // An empty row is there from the start, so that the ladder is seen; it is lit while it is filled.
            sheet.Label(x - box / 2 - 12, y, 70, $"{shell}{"spdf"[kind]}", 30, "ink", "right", "semibold");
            for (int b = 0; b < kind * 2 + 1; b++)
            {
                var square = sheet.Box(x + b * box, y, box, box, "", "panel", "line");
                (square.Corner, square.Thick) = (4, 2);
                square.Paint(at[when], edge: "accent", thick: 3.5);
                if (when + 1 < at.Length) square.Paint(at[when + 1], edge: "line", thick: 2);
                boxes[(shell, kind)].Add((x + b * box, y));
            }
        }
        var arrows = new Dictionary<(int, int), List<Figure>>();
        (double X, double Y, bool Up) Place((int, int) shell, int n)
        {
            var of = boxes[shell];
            bool up = n < of.Count;
            var (x, y) = of[n % of.Count];
            return (x + (up ? -10 : 10), y, up);
        }
        Figure Add((int, int) shell, double t)
        {
            var list = arrows.TryGetValue(shell, out var l) ? l : arrows[shell] = new();
            var (x, y, up) = Place(shell, list.Count);
            var arrow = sheet.Path(x, y, 15, 40, up ? Up : Down, 10, 28, up ? "c1" : "c2", "none", 3.6);
            arrow.Layer = 2;
            list.Add(arrow.Show(t, "pop", 0.25));
            return arrow;
        }
        string Text(IReadOnlyList<Subshell> now, Func<Subshell, bool> lit)
        {
            var inside = core is null ? new HashSet<Subshell>() : PeriodicTable.Filled(core.Number).ToHashSet();
            return (core is null ? "" : $"[{core.Symbol}] ") + string.Join(" ", now.Where(s => !inside.Contains(s)).OrderBy(s => s.Shell).ThenBy(s => s.Kind).Select(s => lit(s) ? $"*{s.Name}^{s.Electrons}^*" : $"{s.Name}^{s.Electrons}^"));
        }
        double end = 0;
        var written = Words(sheet, sheet.Width / 2, input.Tall ? 950 : 700, sheet.Width - 60, "", input.Tall ? 36 : 44);
        for (int k = 0; k < steps.Count; k++)
        {
            var s = steps[k];
            double t = at[k];
            if (s.Fills is { } fills)
            {
                double each = Math.Min(0.2, 1.4 / fills.Electrons);
                for (int n = 0; n < fills.Electrons; n++) Add((fills.Shell, fills.Kind), t + 0.1 + n * each);
            }
            foreach (var (from, to) in s.Moves)
            {
                var source = arrows[(from.Shell, from.Kind)];
                var arrow = source[^1];
                bool wasUp = source.Count <= boxes[(from.Shell, from.Kind)].Count;
                source.RemoveAt(source.Count - 1);
                var list = arrows.TryGetValue((to.Shell, to.Kind), out var l) ? l : arrows[(to.Shell, to.Kind)] = new();
                var (x, y, up) = Place((to.Shell, to.Kind), list.Count);
                arrow.Move(t + 0.2, x, y, 1.0, 0.15);
                if (up != wasUp) arrow.Rotate(t + 0.3, 180, 0.8).Paint(t + 0.6, edge: up ? "c1" : "c2");
                list.Add(arrow);
                foreach (var shell in new[] { from, to })
                    foreach (var f in sheet.Figures.Where(f => f.Kind == FigureKind.Box && f.W == box && boxes[(shell.Shell, shell.Kind)].Any(p => p.X == f.X && p.Y == f.Y)).ToList())
                    {
                        f.Paint(t, edge: "accent", thick: 3.5);
                        if (k + 1 < at.Length) f.Paint(at[k + 1], edge: "line", thick: 2);
                    }
            }
            for (int n = 0; n < s.Leaves.Count; n++)
            {
                var source = arrows[(s.Leaves[n].Shell, s.Leaves[n].Kind)];
                source[^1].Move(t + 0.25 * n, y: Y(s.Leaves[n].Shell, s.Leaves[n].Kind) - 66, seconds: 0.6).Hide(t + 0.25 * n + 0.35, 0.3);
                source.RemoveAt(source.Count - 1);
            }
            for (int n = 0; n < s.Comes.Count; n++) Add((s.Comes[n].Shell, s.Comes[n].Kind), t + 0.3 * n);
            written.Say(t + 0.3, Text(s.After, x => s.Fills is { } f ? x.Name == f.Name : s.Moves.Any(m => m.From.Name == x.Name || m.To.Name == x.Name) || s.Leaves.Concat(s.Comes).Any(l => l.Name == x.Name)));
            var words = Words(sheet, sheet.Width / 2, input.Tall ? 1040 : 772, sheet.Width - 80, Note(c, k) is { } note ? Plain(note) : Says(e, charge, s), 29, "ink", font: "regular", lines: input.Tall ? 2 : 1);
            words.Show(t + 0.1);
            if (k + 1 < at.Length) words.Hide(at[k + 1], 0.2);
            end = t + 1.7;
        }
        return new FigurePlan(sheet) { Steps = at, End = end };
    }
}
