namespace ClickTrail.Core.Video;

/// <summary>Lab set-ups from line drawings, joined and labelled, piece after piece; or pieces side by side.</summary>
internal sealed class LabView : ChemistryView
{
    public override string Name => "lab";
    public override string Takes => "name contents";
    public override string Guide => """
        lab: "distillation": a set-up that is built piece by piece, with its names; the last step shows it at work. Ready:
        """.TrimEnd() + " " + string.Join(", ", LabSetUps.All.Select(s => s.Name)) + ".\n" + """
          "contents": { "conical flask": "NaOH(aq)", "burette": "HCl(aq)" }: what the pieces hold, by the name that stands beside them.
          Or pieces side by side, each with what it is for: "lab": "beaker, burette, condenser" (up to 6). Pieces:
        """.TrimEnd() + " " + string.Join(", ", LabSetUps.Pieces.Select(p => p.Name)) + ".";
    public override bool In(Chemistry c) => c.Lab is not null;

    private static readonly Dictionary<string, string> Other = new(StringComparer.Ordinal)
    {
        ["simple distillation"] = "distillation", ["heating under reflux"] = "reflux", ["collecting gas over water"] = "gas over water", ["gas collection"] = "gas over water", ["evaporation"] = "heating", ["filtering"] = "filtration",
        ["flask"] = "conical flask", ["round-bottomed flask"] = "round flask", ["round bottomed flask"] = "round flask", ["cylinder"] = "measuring cylinder", ["dish"] = "evaporating dish", ["syringe"] = "gas syringe", ["clamp stand"] = "stand",
    };

    internal static (LabSetUp? SetUp, IReadOnlyList<LabSetUps.Piece> Pieces, string? Problem) Read(string? text)
    {
        static string Known(string t) => Other.GetValueOrDefault(t.Trim().ToLowerInvariant(), t.Trim().ToLowerInvariant());
        string whole = Known(text ?? "");
        var none = Array.Empty<LabSetUps.Piece>();
        if (whole.Length == 0) return (null, none, "\"lab\" is empty: write a set-up (distillation) or pieces (beaker, burette).");
        // One name is a set-up when there is one; the piece with the same name is meant among others.
        if (LabSetUps.All.FirstOrDefault(s => s.Name == whole) is { } made) return (made, none, null);
        var pieces = new List<LabSetUps.Piece>();
        foreach (string word in text!.Split(','))
        {
            if (LabSetUps.Pieces.FirstOrDefault(p => p.Name == Known(word)) is { } piece) pieces.Add(piece);
            else return (null, none, $"\"lab\": \"{word.Trim()}\" is not known. Set-ups: {string.Join(", ", LabSetUps.All.Select(s => s.Name))}. Pieces: {string.Join(", ", LabSetUps.Pieces.Select(p => p.Name))}.");
        }
        return pieces.Count > 6 ? (null, none, $"\"lab\" has {pieces.Count} pieces: up to 6 fit in one picture.") : (null, pieces, null);
    }

    public override IEnumerable<string> Problems(Chemistry c)
    {
        var (setUp, pieces, wrong) = Read(c.Lab);
        if (wrong is not null) { yield return wrong; yield break; }
        foreach (var more in TooMany(c, setUp?.Notes.Count ?? pieces.Count)) yield return more;
        if (c.Contents is not { Count: > 0 } holds) yield break;
        if (setUp is null) { yield return "\"contents\" belongs to a set-up: pieces side by side are shown with what they are for."; yield break; }
        foreach (var (piece, what) in holds)
        {
            if (setUp.Parts.All(p => p.Name != piece.Trim().ToLowerInvariant())) yield return $"\"contents\": \"{piece}\" is not a piece of this set-up: {string.Join(", ", setUp.Parts.Select(p => p.Name))}.";
            else if (string.IsNullOrWhiteSpace(what)) yield return $"\"contents\": say what the {piece} holds.";
            else if (what.Length > 40) yield return $"\"contents\": \"{what}\" is longer than 40 letters: name it shortly, and tell the rest.";
        }
    }

    private static string? Holds(Chemistry c, LabPart part) => c.Contents?.FirstOrDefault(h => h.Key.Trim().Equals(part.Name, StringComparison.OrdinalIgnoreCase)).Value is { Length: > 0 } own ? own : part.Holds;

    public override string? Describe(Chemistry c)
    {
        var (setUp, pieces, _) = Read(c.Lab);
        if (setUp is null) return $"Pieces of a laboratory side by side. {string.Join(" ", pieces.Select(p => $"{char.ToUpperInvariant(p.Name[0])}{p.Name[1..]}: {p.Use}."))}";
        return $"A set-up for {(setUp.Name is "gas over water" ? "collecting a gas over water" : setUp.Name == "gas syringe" ? "measuring a gas in a syringe" : setUp.Name)}, piece by piece: {string.Join(", ", setUp.Parts.Select(p => p.Name + (Holds(c, p) is { } h ? $" ({(ChemicalFormula.Try(h) is { } f ? f.Shown : h)})" : "")))}. {setUp.Notes[^1]}";
    }

    public override IEnumerable<string?> Words(Chemistry c) => c.Contents?.Values.Where(v => ChemicalFormula.Try(v) is null) ?? Array.Empty<string>();
    internal static IEnumerable<string> Species(Chemistry c) => c.Contents?.Values.Where(v => v is not null && ChemicalFormula.Try(v) is not null) ?? Array.Empty<string>();

    // ------------------------------------------------------------------------------------------------ the picture

    public override ScenePlan Plan(Chemistry c, PlanInput input)
    {
        var (setUp, pieces, _) = Read(c.Lab);
        return setUp is null ? Row(c, pieces, input) : Built(c, setUp, input);
    }

    private static string Text(string words) => Marked(words) == words ? Plain(words) : Marked(words);

    private static ScenePlan Built(Chemistry c, LabSetUp made, PlanInput input)
    {
        bool tall = input.Tall;
        var sheet = tall ? new FigureSheet(900, 1130) : new FigureSheet();
        var (l, t, r, b) = made.Frame;
        double s = tall ? Math.Min(1.15, Math.Min(830 / (r - l), 600 / (b - t))) : 1, left = tall ? 450 - (l + r) / 2 * s : 0, top = tall ? 40 - t * s : 0;
        var at = Times(c, input, made.Notes.Count, 1.2);
        var stage = new LabStage(sheet, s, left, top, at);
        double under = tall ? stage.On(0, b).Y + 56 : 0;
        for (int k = 0; k < made.Parts.Count; k++)
        {
            var part = made.Parts[k];
            double when = at[part.Step] + 0.35 * made.Parts.Take(k).Count(p => p.Step == part.Step);
            var figures = new List<Figure>();
            foreach (var (x, y, w, h, fill) in part.Levels ?? Array.Empty<(double, double, double, double, string)>()) { var box = stage.Box(x, y, w, h, fill); box.Layer = -1; figures.Add(box); }
            figures.AddRange(part.Shapes.Select(stage.Path));
            stage.Drawn[part.Name] = figures;
            foreach (var f in figures) f.Show(when, "fade", 0.5);
            string? holds = Holds(c, part) is { } text ? Text(text) : null;
            var (tx, ty) = stage.On(part.To.X, part.To.Y);
            if (tall)
            {
                // Numbers in the picture, the names in a list under it.
                double dx = part.At.X - part.To.X, dy = part.At.Y - part.To.Y, far = Math.Max(1, Math.Sqrt(dx * dx + dy * dy)), out1 = Math.Min(48, far * s);
                double nx = Math.Clamp(tx + dx / far * out1, 30, 870), ny = ty + dy / far * out1;
                sheet.Line(tx, ty, nx, ny, "soft", 2).Show(when + 0.2);
                var number = sheet.Box(nx, ny, 40, 40, (k + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), "head", "soft", "ink", 24);
                (number.Shape, number.Font) = ("circle", "semibold");
                number.Show(when + 0.2, "pop");
                double row = under + k * 44;
                sheet.Label(108, row, 40, (k + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), 27, "soft", "right", "semibold").Show(when + 0.2);
                Words(sheet, 124, row, 740, $"{part.Name}{(holds is null ? "" : $": {holds}")}", 27, "ink", "left", "regular").Show(when + 0.2);
                continue;
            }
            var (ax, ay) = part.At;
            var line = part.Align == "center" ? sheet.Line(ax, ay + 18, tx, ty, "soft", 2) : sheet.Line(ax + (part.Align == "right" ? 10 : -10), ay, tx, ty, "soft", 2);
            line.Show(when + 0.2);
            bool inOne = part.Align == "center" && holds is not null;
            Words(sheet, ax, ay, inOne ? 520 : 320, inOne ? $"{part.Name}: {holds}" : part.Name, 27, "ink", part.Align).Show(when + 0.2);
            if (holds is not null && !inOne) Words(sheet, ax, ay + 34, 320, holds, 25, "soft", part.Align, "regular").Show(when + 0.2);
        }
        made.Way(stage);
        double foot = tall ? 1060 : 742;
        var note = Words(sheet, sheet.Width / 2, foot, sheet.Width - 70, Note(c, 0) is { } own ? Text(own) : made.Notes[0], tall ? 28 : 30, "ink", "center", "regular", tall ? 3 : 1);
        note.Show(at[0]);
        for (int k = 1; k < at.Length; k++) note.Say(at[k], Note(c, k) is { } mine ? Text(mine) : made.Notes[k]);
        if (!tall && c.Name is { Length: > 0 } name) Words(sheet, 800, 792, 1500, Plain(name), 27, "soft").Show(at[0]);
        return new FigurePlan(sheet) { Steps = at, End = at[^1] + 4 };
    }

    private static ScenePlan Row(Chemistry c, IReadOnlyList<LabSetUps.Piece> pieces, PlanInput input)
    {
        bool tall = input.Tall;
        var sheet = tall ? new FigureSheet(900, 1130) : new FigureSheet();
        int n = pieces.Count, across = tall ? Math.Min(2, n) : n <= 4 ? n : 3, rows = (n + across - 1) / across;
        double cell = (sheet.Width - 40) / Math.Max(across, tall ? 1 : 2), high = (tall ? 1080 : 780.0) / rows, room = high - (rows == 1 && !tall ? 190 : 150);
        // One scale for all of them: their sizes can be compared.
        double s = Math.Min(rows == 1 ? 1.5 : 1.2, pieces.Min(p => Math.Min((cell - 50) / p.W, room / p.H)));
        var at = Times(c, input, n, 1);
        for (int k = 0; k < n; k++)
        {
            int row = k / across, inRow = Math.Min(across, n - row * across);
            double cx = sheet.Width / 2 + (k % across - (inRow - 1) / 2.0) * cell, y0 = 20 + row * high, foot = y0 + 16 + (room + pieces.Max(p => p.H) * s) / 2;
            var stage = new LabStage(sheet, s, cx - 800 * s, foot - 500 * s, at);
            foreach (var shape in pieces[k].Shapes) stage.Path(shape).Show(at[k], "fade", 0.5);
            sheet.Label(cx, foot + 40, cell - 20, pieces[k].Name, 32, "ink", "center", "semibold").Show(at[k] + 0.1);
            string use = Note(c, k) ?? pieces[k].Use;
            double wide = Math.Min(cell - 36, 440);
            bool two = ChemText.Width(use, 26, false) > wide * 0.96;
            sheet.Label(cx, foot + (two ? 94 : 78), wide, use, 26, "soft", "center", "regular", two ? 2 : 1).Show(at[k] + 0.3);
        }
        return new FigurePlan(sheet) { Steps = at, End = at[^1] + 1.6 };
    }
}
