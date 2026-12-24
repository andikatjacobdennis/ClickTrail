using System.Globalization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

public sealed partial class Chemistry
{
    /// <summary>The periodic table: its steps light parts of it and open elements.</summary>
    public bool Table { get; set; }
}

/// <summary>The periodic table: the whole of it, groups and periods lit, an element opened to its card.</summary>
internal sealed class TableView : ChemistryView
{
    public override string Name => "table";
    public override string TakesInSteps => "light open";
    public override string Guide => """
        table: true, with steps [{ at, light, open, note }]: the periodic table with its 118 elements. light is a part of it: "group 17", "period 3", "noble gas",
        "transition metal", "metal", "d block", "liquid" (at 25 °C) or elements ("Na K Rb"); open shows an element's card: number, mass, group, period, electrons.
        """.TrimEnd();
    public override bool In(Chemistry c) => c.Table;

    private static readonly Dictionary<int, string> GroupNames = new() { [1] = "alkali metals, under hydrogen", [2] = "alkaline earth metals", [16] = "the oxygen group", [17] = "halogens", [18] = "noble gases" };

    /// <summary>The elements a step lights, and what they are called; or what is wrong.</summary>
    internal static (IReadOnlyList<ChemicalElement> Elements, string Title, string? More, string? Problem) Lit(string text)
    {
        string t = Regex.Replace(text.Trim(), @"\s+", " ", RegexOptions.CultureInvariant), low = t.ToLowerInvariant();
        IReadOnlyList<ChemicalElement> Of(Func<ChemicalElement, bool> which) => PeriodicTable.All.Where(which).ToList();
        (IReadOnlyList<ChemicalElement>, string, string?, string?) No(string why) => (Array.Empty<ChemicalElement>(), "", null, why);
        if (Regex.Match(low, @"^(group|period)s? (\d+)$", RegexOptions.CultureInvariant) is { Success: true } m)
        {
            int n = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            if (m.Groups[1].Value == "group")
            {
                if (n is < 1 or > 18) return No($"\"{text}\": groups go from 1 to 18.");
                string? outer = n is <= 2 or >= 13 ? n == 18 ? "full outer shells" : $"{ChemText.Count(n <= 2 ? n : n - 10, "outer electron")}" : null;
                string more = string.Join("; ", new[] { GroupNames.GetValueOrDefault(n), outer }.Where(x => x is not null));
                return (Of(e => e.Group == n), $"Group {n}", more.Length == 0 ? "transition metals"[..(n <= 11 ? 17 : 0)] is { Length: > 0 } w ? w : null : more, null);
            }
            if (n is < 1 or > 7) return No($"\"{text}\": periods go from 1 to 7.");
            return (Of(e => e.Period == n), $"Period {n}", $"{ChemText.Count(n, "shell")} of electrons", null);
        }
        if (Regex.Match(low, @"^([spdf])[- ]block$", RegexOptions.CultureInvariant) is { Success: true } b) return (Of(e => e.Block == b.Groups[1].Value), $"The {b.Groups[1].Value} block", $"the last electrons go into {b.Groups[1].Value} orbitals", null);
        string one = low.EndsWith("ses", StringComparison.Ordinal) ? low[..^2] : low.TrimEnd('s') is "ga" ? "gas" : low.EndsWith('s') && low is not "gas" ? low[..^1] : low;
        if (one is "noble ga") one = "noble gas";
        if (one is "solid" or "liquid" or "gas") return (Of(e => e.State == one), char.ToUpperInvariant(one[0]) + one[1..] + (one == "gas" ? "es" : "s"), "at 25 °C", null);
        if (one is "metal") return (Of(e => e.Metal), "Metals", "at the left and in the middle", null);
        if (one is "nonmetal") one = "non-metal";
        if (PeriodicTable.Families.FirstOrDefault(f => f == one) is { } family)
            return (Of(e => e.Family == family || one == "non-metal" && e.Family is "halogen" or "noble gas" && one == "non-metal"), char.ToUpperInvariant(family[0]) + family[1..] + (family.EndsWith('s') ? "es" : family == "not known" ? "" : "s"), null, null);
        var names = t.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
        var found = names.Select(PeriodicTable.Find).ToList();
        if (found.Count == 0 || found.Any(f => f is null))
            return No($"\"{text}\" is not a part of the periodic table: write \"group 17\", \"period 3\", \"noble gas\", \"d block\", \"metal\", or elements such as \"Na K Rb\"{(found.Count > 1 && found.Any(f => f is not null) ? $" (\"{names[found.IndexOf(null)]}\" is not an element)" : "")}.");
        return (found.Select(f => f!).Distinct().ToList(), List(found.Select(f => f!.Name).Distinct().ToList()), null, null);
    }

    public override IEnumerable<string> Problems(Chemistry c)
    {
        for (int k = 0; k < c.Steps.Count; k++)
        {
            var step = c.Steps[k];
            if (step.Light is null && step.Open is null) yield return $"step {k + 1} of the periodic table needs \"light\" (\"group 17\") or \"open\" (\"Fe\").";
            if (step.Light is { } light && Lit(light).Problem is { } wrong) yield return $"step {k + 1}: {wrong}";
            if (step.Light is { } names && Lit(names) is { Problem: null, Title.Length: > 60 }) yield return $"step {k + 1}: light a few elements at a time, or a group.";
            if (step.Open is { } open && PeriodicTable.Find(open) is null) yield return $"step {k + 1}: \"{open}\" is not an element: write its symbol (Fe), its name (iron) or its number (26).";
        }
    }

    private static string Says(ChemistryStep s) => string.Join(", ", new[]
    {
        s.Light is { } light && Lit(light) is var l ? l.Title + (l.More is null ? "" : $" ({l.More})") : null,
        s.Open is { } open && PeriodicTable.Find(open) is { } e ? $"{e.Name}: number {e.Number}, relative atomic mass {e.Mass}, {(e.Group is { } g ? $"group {g}, " : "")}period {e.Period}" : null,
    }.Where(x => x is not null));

    public override string? Describe(Chemistry c) => "The periodic table with its 118 elements." + (c.Steps.Count == 0 ? "" : $" Lit or opened in turn: {string.Join("; ", c.Steps.Select(Says))}.");

    public override ScenePlan Plan(Chemistry c, PlanInput input)
    {
        bool tall = input.Tall;
        var sheet = tall ? new FigureSheet(900, 1130) : new FigureSheet();
        double w = tall ? 47 : 84, h = tall ? 58 : 77, x0 = tall ? 42 : 62, y0 = tall ? 44 : 38;
        (double X, double Y) Place(ChemicalElement e) => e.Group is { } g ? (x0 + (g - 0.5) * w, y0 + (e.Period - 0.5) * h)
            : (x0 + (2 + (e.Number - (e.Period == 6 ? 57 : 89)) + 0.5) * w, y0 + (7 + (e.Period - 6) + 0.5) * h + (tall ? 18 : 22));
        for (int g = 1; g <= 18; g++) sheet.Label(x0 + (g - 0.5) * w, y0 - (tall ? 16 : 17), w, g.ToString(CultureInfo.InvariantCulture), tall ? 19 : 20, "soft");
        for (int p = 1; p <= 7; p++) sheet.Label(x0 - (tall ? 16 : 24), y0 + (p - 0.5) * h, 40, p.ToString(CultureInfo.InvariantCulture), tall ? 19 : 20, "soft");
        var cells = new Dictionary<int, List<Figure>>();
        foreach (var e in PeriodicTable.All)
        {
            var (x, y) = Place(e);
            var cell = sheet.Box(x, y, w - 5, h - 5, e.Symbol, "panel", "line", "ink", tall ? 23 : 31);
            (cell.Corner, cell.Pad, cell.Font, cell.Thick, cell.Rise) = (5, tall ? 1 : 4, "semibold", 1.5, tall ? "middle" : "bottom");
            cells[e.Number] = new() { cell };
            if (!tall) cells[e.Number].Add(sheet.Label(x - w / 2 + 9, y - h / 2 + 15, w - 16, e.Number.ToString(CultureInfo.InvariantCulture), 17, "soft", "left"));
            foreach (var f in cells[e.Number]) f.Show(0.08 * e.Period, "fade", 0.3);
        }
        foreach (var (period, words) in new[] { (6, tall ? "57–\n71" : "57–71"), (7, tall ? "89–\n103" : "89–103") })
            sheet.Label(x0 + 2.5 * w, y0 + (period - 0.5) * h, w, words, tall ? 17 : 19, "soft", lines: tall ? 2 : 1);
        // The words and the card stand in the space over the middle; upright, under the table.
        double cx = tall ? 450 : x0 + 7 * w, top = tall ? 640 : y0 - 6, wide = tall ? 840 : w * 10 - 30, high = tall ? 420 : h * 3 - 10;
        var at = Times(c, input, c.Steps.Count, 0.8);
        var state = PeriodicTable.All.ToDictionary(e => e.Number, _ => "plain");
        for (int k = 0; k < c.Steps.Count; k++)
        {
            var step = c.Steps[k];
            double t = at[k];
            double? until = k + 1 < at.Length ? at[k + 1] : null;
            var opened = step.Open is { } open ? PeriodicTable.Find(open) : null;
            var lit = step.Light is { } light ? Lit(light).Elements.Select(e => e.Number).ToHashSet() : new HashSet<int>();
            if (opened is not null) lit.Add(opened.Number);
            foreach (var e in PeriodicTable.All)
            {
                string now = lit.Contains(e.Number) ? opened == e ? "open" : "lit" : "quiet";
                if (state[e.Number] == now) continue;
                var cell = cells[e.Number][0];
                if (now == "quiet") cell.Paint(t, "panel", "line", "ink", 1.5); else cell.Paint(t, now == "open" ? "accent" : "accent-soft", "accent", now == "open" ? "on-accent" : "ink", 3);
                if (cells[e.Number].Count > 1) cells[e.Number][1].Paint(t, ink: now == "open" ? "on-accent" : now == "lit" ? "ink" : "soft");
                foreach (var f in cells[e.Number]) f.Fade(t, now == "quiet" ? 0.4 : 1, 0.35);
                state[e.Number] = now;
            }
            var shown = new List<Figure>();
            if (opened is not null) shown.AddRange(Card(sheet, opened, cx, top, wide, high, tall, Note(c, k)));
            else
            {
                var (_, title, more, _) = Lit(step.Light!);
                double size = Math.Min(46, (wide - 40) / Math.Max(1, ChemText.Width(title, 1)));
                shown.Add(sheet.Label(cx, top + (tall ? 110 : 78), wide, title, Math.Max(size, 26), "ink", font: "semibold", lines: size < 26 ? 2 : 1));
                if ((Note(c, k) ?? more) is { } words) shown.Add(sheet.Label(cx, top + (tall ? 180 : 142), wide, words, 30, "ink", lines: 2));
            }
            foreach (var f in shown) { f.Show(t + 0.1); if (until is { } end) f.Hide(end, 0.2); }
        }
        return new FigurePlan(sheet) { Steps = at, End = at.Length == 0 ? 1 : at[^1] + 0.6 };
    }

    private static IEnumerable<Figure> Card(FigureSheet sheet, ChemicalElement e, double cx, double top, double w, double h, bool tall, string? note)
    {
        double left = cx - w / 2, side = tall ? 250 : 190;
        var card = sheet.Area(left, top, w, h, "", "panel", "accent");
        card.Thick = 3;
        yield return card;
        yield return sheet.Label(left + 24, top + (tall ? 50 : 32), side, e.Number.ToString(CultureInfo.InvariantCulture), tall ? 40 : 30, "ink", "left");
        yield return sheet.Label(left + side / 2 + 4, top + h * (tall ? 0.4 : 0.47), side, e.Symbol, tall ? 120 : 88, "accent", font: "semibold");
        yield return sheet.Label(left + side / 2 + 4, top + h - (tall ? 90 : 34), side, e.Mass, tall ? 36 : 28, "ink");
        double x = left + side + 24, wide = w - side - 40;
        yield return sheet.Label(x, top + (tall ? 60 : 36), wide, e.Name, tall ? 50 : 40, "ink", "left", "semibold");
        string electrons = PeriodicTable.Written(PeriodicTable.Electrons(e), e.Number > 2, n => $"^{n}^");
        string place = e.Group is { } g ? $"group {g}, period {e.Period}" : $"period {e.Period}";
        string family = e.Family == "not known" ? "" : ", " + e.Family;
        double size = tall ? 32 : 27, line = tall ? 60 : 42, y = top + (tall ? 140 : 84);
        foreach (var words in new[] { char.ToUpperInvariant(place[0]) + place[1..] + family, note is null ? (e.State is null ? "Made in very small amounts" : $"{(e.State == "solid" ? "A solid" : e.State == "gas" ? "A gas" : "A liquid")} at 25 °C") : Plain(note), $"Electrons: {electrons}" })
        {
            var label = Words(sheet, x, y, wide, words, size, "ink", "left", "regular");
            yield return label;
            y += line;
        }
        if (tall || e.Mass.StartsWith('[')) yield return sheet.Label(left + side + 24, tall ? y + 10 : top + h - 18, wide, e.Mass.StartsWith('[') ? $"{e.Mass}: the mass number of a long-lived isotope" : "number on top, relative atomic mass below", tall ? 26 : 20, "soft", "left");

    }
}
