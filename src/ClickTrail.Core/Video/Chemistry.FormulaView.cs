using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>A formula, part by part: what each letter and number of it says; or its molar mass, element by element.</summary>
internal sealed class FormulaView : ChemistryView
{
    public override string Name => "formula";
    public override string Takes => "name mass places";
    public override bool In(Chemistry c) => c.Formula is not null;

    /// <param name="Marked">The part as it is written.</param>
    /// <param name="Whole">The whole formula with this part lit.</param>
    /// <param name="Words">What it says.</param>
    internal sealed record Part(string Marked, string Whole, string Words);

    internal static IReadOnlyList<Part> Parts(ChemicalFormula f)
    {
        var texts = new List<(string Marked, string? Words)>();
        static string Low(int n) => n > 1 ? $"~{n}~" : "";
        static string Written(IReadOnlyList<FormulaPiece> pieces) => string.Concat(pieces.Select(p => (p.Element?.Symbol ?? (p.Bracket == '(' ? "(" : "[") + Written(p.Group!) + (p.Bracket == '(' ? ")" : "]")) + Low(p.Count)));
        static string Holds(IReadOnlyList<FormulaPiece> pieces, int times)
        {
            var counts = new List<(ChemicalElement E, int N)>();
            void Add(IReadOnlyList<FormulaPiece> of, int by)
            {
                foreach (var p in of)
                    if (p.Element is not { } e) Add(p.Group!, by * p.Count);
                    else if (counts.FindIndex(x => x.E == e) is >= 0 and var k) counts[k] = (e, counts[k].N + by * p.Count);
                    else counts.Add((e, by * p.Count));
            }
            Add(pieces, times);
            return List(counts.Select(x => $"{x.N}\u00A0{x.E.Symbol}").ToList());
        }
        bool one = f.Atoms.Count == 1 && f.Atoms.Sum(a => a.Count) == 1 && f.Charge != 0;
        void Of(IReadOnlyList<FormulaPiece> pieces, int times)
        {
            foreach (var p in pieces)
                if (p.Element is { } e) texts.Add((e.Symbol + Low(p.Count), one ? "1 " + PeriodicTable.IonName(e, f.Charge) : ChemText.Count(p.Count * times, e.Name.ToLowerInvariant() + " atom")));
                else texts.Add(($"{p.Bracket}{Written(p.Group!)}{(p.Bracket == '(' ? ')' : ']')}{Low(p.Count)}", $"{ChemText.Count(p.Count, Written(p.Group!) + " group")}: {Holds(p.Group!, p.Count)}"));
        }
        if (f.Electron) texts.Add(("e", "an electron"));
        for (int k = 0; k < f.Units.Count; k++)
        {
            var u = f.Units[k];
            if (k == 0 && u.Pieces is [{ Group: { } inside, Count: 1 } whole])
            {
                texts.Add((whole.Bracket.ToString(), null));
                Of(inside, 1);
                texts.Add((whole.Bracket == '(' ? ")" : "]", null));
            }
            else if (k == 0) Of(u.Pieces, 1);
            else
            {
                bool water = u.Pieces is [{ Element.Symbol: "H", Count: 2 }, { Element.Symbol: "O", Count: 1 }];
                texts.Add(("·", null));
                texts.Add(((u.Number > 1 ? u.Number.ToString(CultureInfo.InvariantCulture) : "") + Written(u.Pieces), $"{ChemText.Count(u.Number, water ? "water molecule" : Written(u.Pieces) + " unit")}: {Holds(u.Pieces, u.Number)}"));
            }
        }
        if (f.Charge != 0)
            texts.Add(($"^{Charge(f.Charge)}^", f.Electron ? "its charge" : $"charge {(f.Charge > 0 ? "+" : "−")}{Math.Abs(f.Charge)}: {ChemText.Count(Math.Abs(f.Charge), "electron")} {(f.Charge > 0 ? "fewer" : "more")} than protons"));
        if (f.State is { } state) texts.Add(($"~({state})~", state switch { "s" => "solid", "l" => "liquid", "g" => "gas", _ => "dissolved in water" }));
        return texts.Select((t, i) => (t, i)).Where(x => x.t.Words is not null).Select(x => new Part(x.t.Marked, string.Concat(texts.Select((y, j) => j == x.i ? $"*{y.Marked}*" : y.Marked)), x.t.Words!)).ToList();
    }

    /// <summary>One line of the molar mass: an element, how many of it, its mass, and both together.</summary>
    internal static (IReadOnlyList<(ChemicalElement Element, int Count, string Mass, string Together)> Rows, string Sum) MassOf(ChemicalFormula f, int? places)
    {
        static int Decimals(string text) => text.IndexOf('.', StringComparison.Ordinal) is >= 0 and var dot ? text.Length - dot - 1 : 0;
        string One(ChemicalElement e) => places is { } p && !e.Mass.StartsWith('[') ? Math.Round(e.Weight, p, MidpointRounding.AwayFromZero).ToString("F" + p, CultureInfo.InvariantCulture) : e.Mass.Trim('[', ']');
        var rows = f.Atoms.Select(a => (a.Element, a.Count, One(a.Element), (a.Count * decimal.Parse(One(a.Element), CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture))).ToList();
        int shown = Math.Min(2, rows.Min(r => Decimals(r.Item3)));
        return (rows, Math.Round(rows.Sum(r => decimal.Parse(r.Item4, CultureInfo.InvariantCulture)), shown, MidpointRounding.AwayFromZero).ToString("F" + shown, CultureInfo.InvariantCulture));
    }

    public override IEnumerable<string> Problems(Chemistry c)
    {
        if (ChemicalFormula.Problem(c.Formula) is { } wrong) { yield return "\"formula\": " + wrong + (ChemicalEquation.Is(c.Formula!) ? " A reaction goes in \"equation\"." : ""); yield break; }
        var f = ChemicalFormula.Parse(c.Formula!);
        if (c.Places is not null && !c.Mass) yield return "\"places\" goes with \"mass\": true.";
        if (c.Mass && f.Electron) { yield return "an electron has no molar mass to work out: take \"mass\" out."; yield break; }
        int n = c.Mass ? f.Atoms.Count + 1 : Parts(f).Count;
        if (n > (c.Mass ? 8 : 9)) yield return $"\"{c.Formula}\" has too many parts for one picture: show its {(c.Mass ? "mass in an \"amounts\" scene" : "groups in scenes of their own")}.";
        foreach (var more in TooMany(c, n)) yield return more;
    }

    public override string? Describe(Chemistry c)
    {
        var f = ChemicalFormula.Parse(c.Formula!);
        string what = $"The formula {f.Shown}{(c.Name is { Length: > 0 } name ? $", {name}" : "")}";
        return c.Mass ? $"{what}: its molar mass is worked out as {MassOf(f, c.Places).Sum} grams per mole." : $"{what}, part by part: {string.Join("; ", Parts(f).Select(p => p.Words.Replace("~", "", StringComparison.Ordinal)))}.";
    }

    public override ScenePlan Plan(Chemistry c, PlanInput input)
    {
        var f = ChemicalFormula.Parse(c.Formula!);
        var sheet = input.Tall ? new FigureSheet(900, 1100) : new FigureSheet();
        double middle = sheet.Width / 2;
        var parts = Parts(f);
        string whole = f.Marked + (f.State is null ? "" : $"~({f.State})~");
        double size = Math.Min(input.Tall ? 120 : 140, (sheet.Width - 100) / ChemText.Width(whole, 1));
        double top = input.Tall ? 200 : c.Mass ? 130 : 215;
        var big = Words(sheet, middle, top, sheet.Width - 40, whole, size);
        if (c.Name is { Length: > 0 } name) sheet.Label(middle, top + size * 0.75 + 24, sheet.Width - 80, name, 34, "soft");
        double from = top + size * 0.75 + (c.Name is null ? 40 : 90);
        if (c.Mass)
        {
            var (rows, sum) = MassOf(f, c.Places);
            double tall = Math.Min(76, (sheet.Height - from - 130) / (rows.Count + 1)), w = input.Tall ? 860 : 1240, letters = input.Tall ? 25 : 28;
            var table = sheet.Table(middle - w / 2, from, w, new[] { "Element", "Atoms", input.Tall ? "Molar mass" : "Molar mass of the element", "Together" }, Array.Empty<IReadOnlyList<string>>(), tall, letters, new[] { 1.35, 0.7, input.Tall ? 1.1 : 1.45, 1.35 });
            var at = Times(c, input, rows.Count + 1);
            for (int k = 0; k < rows.Count; k++)
            {
                var (e, count, mass, together) = rows[k];
                var row = table.Add(new[] { $"{e.Name}, {e.Symbol}", count.ToString(CultureInfo.InvariantCulture), mass + " g/mol", together + " g/mol" });
                row.Show(at[k], "fade");
                big.Say(at[k], Lit(f, e) + (f.State is null ? "" : $"~({f.State})~"));
            }
            var end = Words(sheet, middle, from + tall * (rows.Count + 1) + 62, sheet.Width - 60, $"{(input.Tall ? "" : "Molar mass of ")}{f.Marked}: *{sum} g/mol*", 40);
            end.Show(at[^1], "rise");
            big.Say(at[^1], whole);
            return new FigurePlan(sheet) { Steps = at, End = at[^1] + 0.6 };
        }
        var times = Times(c, input, parts.Count);
        int across = input.Tall ? parts.Count <= 4 ? 2 : 3 : parts.Count <= 6 ? parts.Count : (parts.Count + 1) / 2, down = (parts.Count + across - 1) / across;
        double gap = 26, wide = Math.Min(330, (sheet.Width - 60 - gap * (across - 1)) / across), high = Math.Min(200, (sheet.Height - from - 30 - gap * (down - 1)) / down);
        for (int k = 0; k < parts.Count; k++)
        {
            int row = k / across, inRow = Math.Min(across, parts.Count - row * across);
            double x = middle + (k % across - (inRow - 1) / 2.0) * (wide + gap), y = from + 20 + high / 2 + row * (high + gap);
            var card = sheet.Box(x, y, wide, high, "", "panel", "accent");
            card.Thick = 3;
            card.Show(times[k], "rise");
            var letters = Words(sheet, x, y - high * 0.24, wide - 20, parts[k].Marked.StartsWith('^') ? Charge(f.Charge) : parts[k].Marked.StartsWith("~(", StringComparison.Ordinal) ? $"({f.State})" : parts[k].Marked, Math.Min(54, (wide - 30) / Math.Max(1, ChemText.Width(parts[k].Marked, 1))), "accent").On(card);
            _ = letters;
            Words(sheet, x, y + high * 0.2, wide - 24, Note(c, k) is { } note ? Plain(note) : parts[k].Words, 26, "ink", font: "regular", lines: 3).On(card);
            big.Say(times[k], parts[k].Whole);
            if (k + 1 < parts.Count) card.Paint(times[k + 1], edge: "line", thick: 2);
        }
        return new FigurePlan(sheet) { Steps = times, End = times.Length == 0 ? 0.5 : times[^1] + 0.6 };
    }

    /// <summary>The whole formula with one element lit wherever it stands.</summary>
    private static string Lit(ChemicalFormula f, ChemicalElement e)
    {
        string Of(IReadOnlyList<FormulaPiece> pieces) => string.Concat(pieces.Select(p =>
        {
            string low = p.Count > 1 ? $"~{p.Count}~" : "";
            return p.Element == e ? $"*{e.Symbol}{low}*" : p.Element is { } other ? other.Symbol + low : (p.Bracket == '(' ? "(" : "[") + Of(p.Group!) + (p.Bracket == '(' ? ")" : "]") + low;
        }));
        return string.Join("·", f.Units.Select(u => (u.Number > 1 ? u.Number.ToString(CultureInfo.InvariantCulture) : "") + Of(u.Pieces))) + (f.Charge != 0 ? $"^{Charge(f.Charge)}^" : "");
    }
}
