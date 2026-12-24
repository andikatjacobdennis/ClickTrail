using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>A query's clauses in a window: they are typed, then each is lit while it does its work.</summary>
internal sealed class QueryWindow
{
    private readonly IReadOnlyList<(string Text, int Clause)> _lines;
    private readonly FigureSheet _sheet;
    private readonly double _right;

    public QueryWindow(FigureSheet sheet, SqlQuery q, double left, double top, double w, double size, int most, double badges = 0)
    {
        _lines = q.Lines(most);
        (_sheet, _right) = (sheet, left + w);
        double high = _lines.Count * size * FigureKit.CodeLine + 30;
        int longest = _lines.Max(l => l.Text.Length);
        // The letters keep clear of the numbers at the right.
        Panel = sheet.CodeWindow(left, top, w, high, _lines.Select(l => l.Text).ToList(), "sql", null, Math.Min(size, (w - 40 - badges) / (longest * FigureKit.CodeLetter)), numbers: false);
        Bottom = top + high;
    }

    public CodePanel Panel { get; }
    public double Bottom { get; }
    public static double Width(SqlQuery q, double size, int most) => q.Lines(most).Max(l => l.Text.Length) * size * FigureKit.CodeLetter + 44;

    /// <summary>A clause is lit, the others step back, and its turn is written beside it.</summary>
    public void Light(int clause, int turn, double at, double? until)
    {
        var mine = Enumerable.Range(0, _lines.Count).Where(i => _lines[i].Clause == clause).ToList();
        Panel.Mark(mine[0], mine[^1], at, until);
        for (int i = 0; i < _lines.Count; i++) Panel.Lines[i].Fade(at, _lines[i].Clause == clause ? 1 : 0.77, 0.3);
        double d = Panel.LineHeight * 0.82;
        var badge = _sheet.Box(_right - 30, Panel.Y(mine[0]), d, d, turn.ToString(CultureInfo.InvariantCulture), "accent", "none", "on-accent", d * 0.62).On(Panel.Window);
        (badge.Shape, badge.Pad, badge.Font, badge.Layer, badge.Name) = ("circle", 1, "bold", 3, $"turn {turn}");
        badge.Show(at, "pop", 0.35);
    }

    public void AllBack(double at) { foreach (var l in Panel.Lines) l.Fade(at, 1, 0.3); }
}

public sealed partial class TableFamily
{
    private static bool AllNumbers(IEnumerable<Datum> values) => values.Where(x => !x.IsNull).ToList() is { Count: > 0 } all && all.All(x => x.Kind == DatumKind.Number);

    private static IReadOnlyList<GridHead> ResultHeads(SqlRun run) => run.Columns.Select((c, i) => new GridHead(c, Right: AllNumbers(run.Made.Select(m => m.Cells[i])), Sorted: run.OrderedBy.Count > 0 && run.OrderedBy[0] == i)).ToList();

    /// <summary>The words where a table has no rows.</summary>
    private static Figure None(FigureSheet sheet, Grid g, double at)
    {
        var f = sheet.Box(g.Left + g.Fit.Width / 2, g.Y(0), Math.Max(g.Fit.Width, g.Fit.Size * 6), g.Fit.Row - 6, "no rows", "none", "none", "soft", g.Fit.Size);
        (f.Shape, f.Name) = ("none", "no rows");
        return f.Show(at);
    }

    // ------------------------------------------------------------------ a query and its result

    private static FigurePlan PlanResult(TableScene v, PlanInput input)
    {
        var tables = v.All;
        var q = SqlReader.Query(v.Query);
        var run = SqlRun.Of(q, tables, v.Habits);
        var (sheet, w, h) = Board(input);
        var keys = new TypedKeys();
        int most = input.Tall ? 54 : 84;
        double codeSize = q.Lines(most).Count > 5 ? 24 : 28;
        double codeW = input.Tall ? w : Math.Clamp(QueryWindow.Width(q, codeSize, most) + 40, 760, w);
        var window = new QueryWindow(sheet, q, (w - codeW) / 2, 6, codeW, codeSize, most);

        // The tables it reads (one that is joined with itself stands there once), and beside or under them the result.
        var sources = run.Sources.Distinct().ToList();
        var asked = sources.Select(t => (Heads: HeadsOf(t, t.Numbers, types: false), Rows: (IReadOnlyList<IReadOnlyList<Datum>>)t.Rows, Most: (double)t.Rows.Count)).ToList();
        var result = run.Rows.ToList();
        bool cut = result.Count > MostRows;
        int shown = cut ? MostRows - 1 : result.Count;
        double most2 = Math.Max(1, cut ? MostRows : result.Count);
        var answer = (Heads: ResultHeads(run), Rows: (IReadOnlyList<IReadOnlyList<Datum>>)result.Take(shown).ToList(), Most: most2);
        double top = window.Bottom + 34, bottom = h - 84, arrow = 120, gap = 70;
        int n = sources.Count;
        IReadOnlyList<GridFit> fits;
        GridFit last;
        double size = 33;
        if (input.Tall)
        {
            // One under the other: both have to fit in height, all with letters of one size.
            double rows = asked.Max(a => a.Most) + most2, high = (bottom - top - 60) / (rows * 1.86 + 2 * (1.95 + 1.75));
            size = Math.Min(size, high);
            fits = GridFit.Share(asked, w - (n - 1) * gap - n * GridFit.SignsOf(size), 9999, size);
            last = GridFit.One(answer.Heads, answer.Rows, most2, w - GridFit.SignsOf(size) * 2, 9999, fits[0].Size);
            if (last.Size < fits[0].Size) fits = GridFit.Share(asked, w - (n - 1) * gap - n * GridFit.SignsOf(size), 9999, last.Size);
        }
        else
        {
            for (int pass = 0; pass < 2; pass++)
            {
                double room = w - (n - 1) * gap - arrow - (n + 1) * GridFit.SignsOf(size);
                size = GridFit.Share(asked.Append(answer).ToList(), room, bottom - top - GridFit.Title(size), size)[0].Size;
            }
            var all = GridFit.Share(asked.Append(answer).ToList(), w - (n - 1) * gap - arrow - (n + 1) * GridFit.SignsOf(size), 9999, size);
            (fits, last) = (all.Take(n).ToList(), all[^1]);
        }
        size = last.Size;
        double wide = fits.Sum(f => f.Width + f.Signs) + (n - 1) * gap, x = input.Tall ? (w - wide) / 2 : (w - wide - arrow - last.Width - last.Signs) / 2;
        double tallest = asked.Select((a, i) => fits[i].High(a.Most)).Append(input.Tall ? 0 : last.High(most2)).Max() + GridFit.Title(size), y = input.Tall ? top : top + Math.Max(0, Math.Min(60, (bottom - top - tallest) / 2));
        var grids = new List<Grid>();
        for (int i = 0; i < n; i++)
        {
            x += fits[i].Signs;
            var g = new Grid(sheet, sources[i].Name, x, y, fits[i], asked[i].Heads, sources[i].Name);
            for (int r = 0; r < sources[i].Rows.Count; r++) g.Row(r.ToString(CultureInfo.InvariantCulture), Enumerable.Range(0, sources[i].Columns.Count).Select(c => sources[i].At(r, c)).ToList(), r);
            grids.Add(g);
            x += fits[i].Width + gap;
        }
        double under = grids.Max(g => g.Bottom(g.Rows.Count));
        var answers = new Grid(sheet, "result", input.Tall ? (w - last.Width + last.Signs) / 2 : x - gap + arrow + last.Signs, input.Tall ? under + 60 : y, last, answer.Heads, "Result");

        double typing = TypeFor(input, q.Text.Length);
        var takes = new[] { typing + 0.4, 1.3, 0.9 + shown * 0.2 };
        var times = Stages(v, input, takes);
        keys.Type(window.Panel.Lines, times[0], typing);

        // Which rows it uses: those of a group have the group's number and colour.
        var note = NoteLine(sheet, w, h - 40);
        bool grouped = run.Groups is { Count: > 1 } && q.GroupBy.Count > 0;
        string Tone(int g) => "c" + (g % 6 + 1).ToString(CultureInfo.InvariantCulture);
        var groupOf = new Dictionary<int, int>();
        if (grouped) for (int m = 0; m < run.Result.Count; m++) groupOf[run.Made[run.Result[m]].Of] = m;
        int used = 0;
        for (int i = 0; i < n; i++)
        {
            var of = Enumerable.Range(0, run.Sources.Count).Where(s => ReferenceEquals(run.Sources[s], sources[i])).ToList();
            var lit = of.Select(run.Used).Aggregate((a, b) => a.Zip(b, (p, r) => p || r).ToList());
            for (int r = 0; r < sources[i].Rows.Count; r++)
            {
                var row = grids[i].Rows[r.ToString(CultureInfo.InvariantCulture)];
                if (!lit[r]) { row.Body.Fade(times[1], 0.34); continue; }
                used++;
                int g = !grouped ? -1 : groupOf.Where(x2 => run.Groups![x2.Key].Rows.Any(k => of.Any(s => run.Kept[k].From[s] == r))).Select(x2 => x2.Value).DefaultIfEmpty(-1).First();
                row.Tint(times[1], g >= 0 ? Tone(g) : "accent");
                if (g >= 0) row.Sign(times[1] + 0.1, null, null, Tone(g), (g + 1).ToString(CultureInfo.InvariantCulture));
                else row.Sign(times[1] + 0.1, null, "tick", "accent");
            }
        }
        string matched = NoteOf(v, 1, n > 1 ? "" : grouped ? $"Rows with the same {string.Join(" and ", q.GroupBy.Select(q.Written))} make one group." : q.Where is null ? "" : $"{used} of {Rows(sources[0].Rows.Count)} match.");
        string first = NoteOf(v, 0, "");
        if (first.Length > 0) note.Say(times[0], first);
        if (matched != first) note.Say(times[1], matched);
        string done = NoteOf(v, 2, matched);
        if (done != matched) note.Say(times[2], done);

        // The result fills in, row by row.
        double t = times[2];
        var sign = input.Tall ? sheet.Icon(w / 2, under + 34, 40, "arrow-down", "accent") : sheet.Icon(x - gap + arrow / 2, y + tallest / 2 + GridFit.Title(size) / 2, 48, "arrow-right", "accent");
        sign.Name = "arrow";
        sign.Show(t, input.Tall ? "drop" : "left");
        answers.Come(t);
        for (int k = 0; k < shown; k++)
        {
            var row = answers.Row(k.ToString(CultureInfo.InvariantCulture), result[k], k);
            row.Body.Show(t + 0.35 + k * 0.2, input.Tall ? "drop" : "left", 0.4);
            if (grouped) row.Sign(t + 0.45 + k * 0.2, null, null, Tone(k), (k + 1).ToString(CultureInfo.InvariantCulture));
        }
        if (cut) answers.More(result.Count - shown, shown).Show(t + 0.4 + shown * 0.2);
        if (result.Count == 0) None(sheet, answers, t + 0.4);
        return new FigurePlan(sheet) { Steps = times, Keys = keys.Keys, OtherKeys = keys.OtherKeys, End = t + takes[2], Notes = run.Notes };
    }

    // ------------------------------------------------------------------ clause by clause

    /// <summary>The rows of a stage of the working table: their names, their cells, and their places.</summary>
    private sealed record Working(IReadOnlyList<GridHead> Heads, IReadOnlyList<(string Id, Datum[] Cells)> Rows, double Most);

    /// <summary>The most rows the working table of a query ever has.</summary>
    private static int MostWorking(SqlRun run) => run.Joined.Max(j => j.Count);

    private static FigurePlan PlanClauses(TableScene v, PlanInput input)
    {
        var tables = v.All;
        var q = SqlReader.Query(v.Query);
        var run = SqlRun.Of(q, tables, v.Habits);
        var (sheet, w, h) = Board(input);
        var keys = new TypedKeys();
        double codeSize = input.Tall ? 25 : 26, codeW = input.Tall ? w : 650;
        int most = (int)((codeW - 100) / (codeSize * FigureKit.CodeLetter));
        // A short query and few rows stand a little lower, so that they are not stuck to the title.
        double drop = input.Tall ? 0 : Math.Clamp((h - 96 - 64 - Math.Max(q.Lines(most).Count * codeSize * FigureKit.CodeLine + 30, MostWorking(run) * 50 + 60)) / 2, 0, 56);
        var window = new QueryWindow(sheet, q, 0, input.Tall ? 6 : 64 + drop, codeW, codeSize, most, 56);
        double left = input.Tall ? 0 : codeW + 40, room = w - left, top = input.Tall ? window.Bottom + 62 : 64 + drop, bottom = h - 96;

        // The working table at every stage, so that its letters keep one size.
        var aliases = q.Sources.Select(s => s.Alias).ToList();
        bool many = aliases.Count > 1;
        var named = run.Query.Items.SelectMany(i => i.Value?.All ?? Enumerable.Range(0, run.Fields.Count).Where(f => i.AllOf is { Length: 0 } || aliases[run.Fields[f].Source].Equals(i.AllOf, StringComparison.OrdinalIgnoreCase)).Select(f => new SqlExpr { Kind = SqlKind.Column, Index = f }))
            .Concat(new[] { q.Where, q.Having }.Concat(q.Joins.Select(j => j.On)).Concat(q.GroupBy).Concat(q.OrderBy.Select(o => o.Value)).SelectMany(e => e?.All ?? Array.Empty<SqlExpr>())).Where(e => e.Kind == SqlKind.Column).Select(e => e.Index).ToHashSet();
        // "c.name" in the heading, as the query writes it; a longer name stands under it.
        bool shortly = aliases.All(a => a.Length <= 2);
        // Columns the query never names are left out when all of them are too many to read.
        var seen = Enumerable.Range(0, run.Fields.Count).Where(f => run.Fields.Count <= (input.Tall ? 5 : 6) || named.Contains(f)).ToList();
        Working Joined(int j)
        {
            var mine = seen.Where(f => run.Fields[f].Source <= j).ToList();
            var heads = mine.Select(f =>
            {
                var column = run.Sources[run.Fields[f].Source].Columns[run.Fields[f].Column];
                string alias = aliases[run.Fields[f].Source];
                return new GridHead(many && shortly ? $"{alias}.{column.Name}" : column.Name, many && !shortly ? alias : null, column.Key, column.Links is not null && !column.Key, AllNumbers(run.Joined[j].Select(r => r.Cells[f])));
            }).ToList();
            return new(heads, run.Joined[j].Select(r => (r.Id, mine.Select(f => r.Cells[f]).ToArray())).ToList(), run.Joined[j].Count);
        }
        var joined = Enumerable.Range(0, run.Joined.Count).Select(Joined).ToList();
        double gaps = run.Groups is { Count: > 1 } && q.GroupBy.Count > 0 ? (run.Groups.Count - 1) * 0.35 : 0;
        joined[^1] = joined[^1] with { Most = Math.Max(joined[^1].Most, run.Kept.Count + gaps) };
        Working? folded = null;
        if (run.Groups is { } groups && q.GroupBy.Count > 0)
        {
            var cells = groups.Select((g, i) => ("g" + i.ToString(CultureInfo.InvariantCulture), g.Keys.Concat(g.Totals).ToArray())).ToList();
            folded = new(run.Keys.Concat(run.Totals).Select((k, i) => new GridHead(k.Kind == SqlKind.Column ? k.Name : q.Written(k), Right: AllNumbers(cells.Select(c => c.Item2[i])))).ToList(), cells, groups.Count);
        }
        string IdOf(SqlMade m) => run.Groups is null ? run.Kept[m.Of].Id : "g" + m.Of.ToString(CultureInfo.InvariantCulture);
        var made = new Working(ResultHeads(run), run.Made.Select(m => (IdOf(m), m.Cells)).ToList(), Math.Max(1, run.Made.Count));
        // Asking for every column as it stands changes nothing in the table.
        var before = folded ?? joined[^1];
        bool same = made.Heads.Count == before.Heads.Count && made.Rows.All(r => before.Rows.FirstOrDefault(b => b.Id == r.Id) is { Cells: { } was } && was.SequenceEqual(r.Cells)) && made.Heads.Zip(before.Heads, (a, b) => a.Name == b.Name).All(x => x)
            && (folded is not null || run.Groups is null);
        double size = 30;
        foreach (var p in joined.Append(folded).Append(made)) if (p is not null) size = Math.Min(size, GridFit.One(p.Heads, p.Rows.Select(r => r.Cells), p.Most, room - GridFit.SignsOf(size), bottom - top, size).Size);

        var stages = q.Working;
        double typing = TypeFor(input, q.Text.Length);
        double Takes(string clause) => clause switch { "FROM" => 0.9, "WHERE" => 2.3, "GROUP BY" => 3.0, "HAVING" => 2.3, "SELECT" => (same ? 0.8 : 1.7) + (run.Groups is not null && folded is null ? 0.9 : 0) + (q.Distinct ? 2.0 : 0), "ORDER BY" => 1.3, "LIMIT" => 1.8, _ => 1.1 };
        var times = Stages(v, input, stages.Select(s => Takes(q.Clauses[s].Name)).ToList(), typing + 0.7);
        keys.Type(window.Panel.Lines, 0.15, typing);
        var note = NoteLine(sheet, w, h - 42);
        var state = sheet.Label(left + room / 2, top - 30, room - 20, "", 27, "ink", "center", "semibold");
        state.Name = "state";

        Grid? now = null;
        int panel = 0;
        Grid Put(Working p, double at, string how, double each = 0.06)
        {
            now?.Leave(at);
            var fit = GridFit.One(p.Heads, p.Rows.Select(r => r.Cells), p.Most, room - GridFit.SignsOf(size), 9999, size);
            var g = new Grid(sheet, "table" + (++panel).ToString(CultureInfo.InvariantCulture), left + (room - fit.Width + fit.Signs) / 2, top, fit, p.Heads);
            for (int r = 0; r < p.Rows.Count; r++) g.Row(p.Rows[r].Id, p.Rows[r].Cells, r);
            g.Come(at + (panel > 1 ? 0.2 : 0), how, each);
            return now = g;
        }
        // Rows get a tick, a cross or a question mark; then only those with a tick stay.
        void Judge(double at, double? until, IReadOnlyList<(string Id, bool? Good)> rows, IEnumerable<int> about)
        {
            foreach (int c in about) now!.Light(c, at, until);
            foreach (var (id, good) in rows)
            {
                var row = now!.Rows[id];
                row.Sign(at + 0.2, null, good is null ? "question" : good.Value ? "tick" : "cross", good is null ? "warn" : good.Value ? "good" : "bad");
                if (good != true) row.Body.Fade(at + 0.5, 0.45);
            }
            int place = 0;
            foreach (var (id, good) in rows)
            {
                var row = now!.Rows[id];
                if (good != true) { row.Body.Hide(at + 1.5, 0.3); now.Rows.Remove(id); }
                else { row.Go(at + 1.7, place++, 0.5); row.NoSign(at + 1.7); }
            }
        }
        string Tone(int g) => "c" + (g % 6 + 1).ToString(CultureInfo.InvariantCulture);
        double end = 0;
        for (int s = 0; s < stages.Count; s++)
        {
            var clause = q.Clauses[stages[s]];
            double t = times[s];
            double? until = s + 1 < times.Length ? times[s + 1] : null;
            window.Light(stages[s], s + 1, t, until);
            string said;
            int count;
            double told = t + 0.2;
            switch (clause.Name)
            {
                case "FROM":
                    Put(joined[0], t, "left");
                    (said, count) = ($"FROM: start with the rows of {q.From.Table}.", run.Joined[0].Count);
                    break;
                case "WHERE":
                {
                    var rows = run.Joined[^1].Select((r, i) => (r.Id, run.Where![i])).ToList();
                    Judge(t, until, rows, q.Where!.All.Where(e => e.Kind == SqlKind.Column).Select(e => seen.IndexOf(e.Index)).Distinct());
                    (said, count) = ("WHERE: keep the rows for which it is true." + (run.Where!.Any(x => x is null) ? " With NULL nobody knows, so those rows go." : ""), run.Kept.Count);
                    told = t + 1.7;
                    break;
                }
                case "GROUP BY":
                {
                    // The rows go to their groups; then each group folds into one row.
                    foreach (var k in run.Keys.SelectMany(k => k.All).Where(e => e.Kind == SqlKind.Column)) now!.Light(seen.IndexOf(k.Index), t, null);
                    var old = now!;
                    double place = 0;
                    var first = new List<double>();
                    for (int g = 0; g < run.Groups!.Count; g++)
                    {
                        first.Add(place);
                        foreach (int r in run.Groups[g].Rows)
                        {
                            var row = old.Rows[run.Kept[r].Id];
                            row.Tint(t + 0.1, Tone(g));
                            row.Sign(t + 0.2, null, null, Tone(g), (g + 1).ToString(CultureInfo.InvariantCulture));
                            row.Go(t + 0.4, place++, 0.8);
                        }
                        place += 0.35;
                    }
                    for (int g = 0; g < run.Groups.Count; g++)
                        foreach (int r in run.Groups[g].Rows)
                        {
                            // They go into the first one of their group, and out of sight as they do: words never lie on words.
                            var row = old.Rows[run.Kept[r].Id];
                            row.Go(t + 1.9, first[g], 0.45);
                            if (r != run.Groups[g].Rows[0]) row.Body.Hide(t + 1.9, 0.25);
                        }
                    var grid = Put(folded!, t + 2.2, "none", 0);
                    for (int g = 0; g < run.Groups.Count; g++)
                    {
                        var row = grid.Rows["g" + g.ToString(CultureInfo.InvariantCulture)];
                        row.Tint(t, Tone(g), 0.01);
                        row.Sign(t + 2.4, null, null, Tone(g), (g + 1).ToString(CultureInfo.InvariantCulture));
                    }
                    (said, count) = ($"GROUP BY: rows with the same {string.Join(" and ", q.GroupBy.Select(q.Written))} go together, and each group becomes one row.", run.Groups.Count);
                    told = t + 2.3;
                    break;
                }
                case "HAVING":
                {
                    if (folded is null) Put(new(run.Totals.Select((k, i) => new GridHead(q.Written(k), Right: true)).ToList(), run.Groups!.Select((g, i) => ("g" + i.ToString(CultureInfo.InvariantCulture), g.Totals)).ToList(), 1), t, "fade");
                    Judge(t + (folded is null ? 0.6 : 0), until, run.Groups!.Select((g, i) => ("g" + i.ToString(CultureInfo.InvariantCulture), run.Having![i])).ToList(), Enumerable.Range(folded is null ? 0 : run.Keys.Count, run.Totals.Count).Where(i => q.Having!.All.Any(e => e.Same == run.Totals[i - (folded is null ? 0 : run.Keys.Count)].Same)));
                    (said, count) = ("HAVING: keep the groups for which it is true.", run.Made.Count);
                    told = t + 1.7;
                    break;
                }
                case "SELECT":
                {
                    double at = t, swap = 0.8;
                    if (run.Groups is not null && folded is null && now is not null && q.Having is null)
                    {
                        // Totals without GROUP BY: all the rows fold into one, and as they meet the totals take their place.
                        foreach (var row in now.Rows.Values.ToList())
                        {
                            row.Tint(t, "accent");
                            if (row.Place > 0.5) row.Body.Hide(t + 0.6, 0.3);
                            row.Go(t + 0.6, 0, 0.6);
                        }
                        (at, swap) = (at + 1.0, 0);
                    }
                    if (same) for (int c = 0; c < made.Heads.Count; c++) now!.Light(c, t, until);
                    else
                    {
                        // What is not asked for steps back first.
                        if (run.Groups is null) for (int c = 0; c < seen.Count; c++)
                            if (!q.Items.SelectMany(i => i.Value?.All ?? new[] { new SqlExpr { Kind = SqlKind.Column, Index = i.AllOf is { Length: 0 } || aliases[run.Fields[seen[c]].Source].Equals(i.AllOf, StringComparison.OrdinalIgnoreCase) ? seen[c] : -1 } }).Any(e => e.Index == seen[c]))
                            {
                                now!.Names[c].Fade(at, 0.25);
                                now.Unders[c]?.Fade(at, 0.25);
                                foreach (var row in now.Rows.Values) row.Cells[c].Fade(at, 0.25);
                            }
                            else now!.Light(c, at, at + 0.9);
                        Put(made, at + swap, "none", 0);
                        at += swap;
                    }
                    (said, count) = (run.Groups is not null && folded is null ? "SELECT: all the rows are added up, and become one." : "SELECT: only what was asked for is left.", run.Made.Count);
                    if (q.Distinct)
                    {
                        var stay = run.Distinct.ToHashSet();
                        double d = at + 0.9;
                        int place = 0;
                        for (int m = 0; m < run.Made.Count; m++)
                        {
                            var row = now!.Rows[IdOf(run.Made[m])];
                            if (stay.Contains(m)) { row.Go(d + 0.9, place++, 0.5); continue; }
                            row.Sign(d, null, "copy", "warn");
                            row.Body.Fade(d + 0.2, 0.45).Hide(d + 0.8, 0.3);
                            now.Rows.Remove(IdOf(run.Made[m]));
                        }
                        (said, count) = ("SELECT DISTINCT: only what was asked for is left, and every row once.", run.Distinct.Count);
                    }
                    told = at + 0.2;
                    break;
                }
                case "ORDER BY":
                {
                    if (run.OrderedBy[0] is >= 0 and var by) now!.Sorted(by, q.OrderBy[0].Down, t, null);
                    for (int k = 0; k < run.Ordered.Count; k++) now!.Rows[IdOf(run.Made[run.Ordered[k]])].Go(t + 0.2, k, 0.9);
                    (said, count) = ($"ORDER BY: the rows go in order of {q.Written(q.OrderBy[0].Value)}{(q.OrderBy[0].Down ? ", the largest first" : "")}.", run.Ordered.Count);
                    if (run.Made.Any(m => run.OrderedBy[0] >= 0 && m.Cells[run.OrderedBy[0]].Kind == DatumKind.Text)) said = $"ORDER BY: the rows go in order of {q.Written(q.OrderBy[0].Value)}{(q.OrderBy[0].Down ? ", from the end of the alphabet" : "")}.";
                    break;
                }
                case "LIMIT":
                {
                    var stay = run.Result.ToHashSet();
                    int place = 0;
                    foreach (int m in run.Ordered)
                    {
                        var row = now!.Rows[IdOf(run.Made[m])];
                        if (stay.Contains(m)) { row.Tint(t, "accent"); row.Go(t + 1.3, place++, 0.5); continue; }
                        row.Body.Fade(t + 0.2, 0.4).Hide(t + 1.1, 0.3);
                    }
                    // When there are no more rows than that, nothing goes, and that is said.
                    string atMost = q.Limit == 1 ? "1 row" : $"{q.Limit} rows";
                    (said, count) = (q.Offset > 0 ? $"LIMIT: leave out the first {q.Offset}, and keep the next {q.Limit}."
                        : run.Ordered.Count == 0 ? $"LIMIT: at most {atMost}, and there are none."
                        : run.Ordered.Count <= q.Limit ? $"LIMIT: at most {atMost}, so {(run.Ordered.Count == 1 ? "it stays" : $"all {run.Ordered.Count} stay")}."
                        : q.Limit == 1 ? "LIMIT: keep only the first row." : $"LIMIT: keep the first {q.Limit} rows.", run.Result.Count);
                    told = t + 1.2;
                    break;
                }
                default:
                {
                    int j = Enumerable.Range(0, stages.Count).Take(s).Count(i => q.Clauses[stages[i]].Name.EndsWith("JOIN", StringComparison.Ordinal));
                    var join = q.Joins[j];
                    Put(joined[j + 1], t, "none", 0);
                    string partner = join.Source.Table;
                    said = join.Kind switch
                    {
                        JoinKind.Inner => $"JOIN: each row stands beside the rows of {partner} that match it.",
                        JoinKind.Left => $"LEFT JOIN: rows without a match in {partner} stay, with NULL.",
                        JoinKind.Right => $"RIGHT JOIN: every row of {partner} stays, with NULL where nothing matches.",
                        JoinKind.Full => "FULL JOIN: every row of both sides stays, with NULL where nothing matches.",
                        _ => $"CROSS JOIN: every row stands beside every row of {partner}.",
                    };
                    count = run.Joined[j + 1].Count;
                    break;
                }
            }
            note.Say(t, NoteOf(v, s, said));
            state.Say(told, $"After {clause.Name}: {Rows(count)}");
            if (count == 0) { None(sheet, now!, told + 0.3); end = Math.Max(end, told + 0.7); }
            end = Math.Max(end, t + Takes(clause.Name));
        }
        window.AllBack(Math.Max(end, sheet.Last) + 0.1);
        return new FigurePlan(sheet) { Steps = times, Keys = keys.Keys, OtherKeys = keys.OtherKeys, End = Math.Max(end, sheet.Last), Notes = run.Notes };
    }

    // ------------------------------------------------------------------ joins compared

    private static string Quoted(string name) => name.Length > 0 && name.All(c => char.IsLetterOrDigit(c) || c == '_') && !char.IsDigit(name[0]) ? name : $"\"{name}\"";

    /// <summary>What the joined rows show when the author does not say: of each table the first column that is no key.</summary>
    private static string JoinShow(TableScene v, IReadOnlyList<DataTable> tables) => v.Show ?? string.Join(", ", tables.Take(2).Select(t => $"{Quoted(t.Name)}.{Quoted((t.Columns.FirstOrDefault(c => !c.Key && c.Links is null && !Regex(v.Join, t.Name, c.Name)) ?? t.Columns[0]).Name)}"));

    private static bool Regex(string? on, string table, string column) => on is not null && on.Replace(" ", "").Contains($"{table}.{column}", StringComparison.OrdinalIgnoreCase);

    internal static string JoinQuery(TableScene v, IReadOnlyList<DataTable> tables, JoinKind kind) =>
        $"SELECT {JoinShow(v, tables)} FROM {Quoted(tables[0].Name)} {(kind == JoinKind.Inner ? "INNER" : kind.ToString().ToUpperInvariant())} JOIN {Quoted(tables[1].Name)}{(kind == JoinKind.Cross ? "" : " ON " + v.Join)}";

    private static FigurePlan PlanJoins(TableScene v, PlanInput input)
    {
        var tables = v.All;
        var (a, b) = (tables[0], tables[1]);
        var kinds = v.Kinds is { Count: > 0 } own ? own : new List<JoinKind> { JoinKind.Inner, JoinKind.Left, JoinKind.Right, JoinKind.Full };
        var runs = kinds.Select(k => SqlRun.Of(SqlReader.Query(JoinQuery(v, tables, k)), tables, v.Habits)).ToList();
        var pairs = SqlRun.Of(SqlReader.Query(JoinQuery(v, tables, JoinKind.Inner)), tables, v.Habits).Kept.Select(r => (A: r.From[0], B: r.From[1])).ToList();
        var (sheet, w, h) = Board(input);
        bool Cut(SqlRun r) => r.Kept.Count > MostRows;
        int Shown(SqlRun r) => Cut(r) ? MostRows - 1 : r.Kept.Count;
        double most = runs.Max(r => (double)Math.Min(MostRows, r.Kept.Count));

        // The join as it is written, and under it a button for each kind with how many rows it gives.
        var bar = sheet.Area(0, 6, w, 60, "", "window", "line");
        (bar.Corner, bar.Shadow, bar.Name) = (12, true, "join");
        string Line(JoinKind k) => $"FROM {Quoted(a.Name)} {(k == JoinKind.Inner ? "INNER" : k.ToString().ToUpperInvariant())} JOIN {Quoted(b.Name)}{(k == JoinKind.Cross ? "" : " ON " + v.Join)}";
        double lineSize = Math.Min(28, (w - 60) / (kinds.Max(k => Line(k).Length) * FigureKit.CodeLetter));
        double chip = Math.Min(236, (w - (kinds.Count - 1) * 14) / kinds.Count), chipX = (w - kinds.Count * chip - (kinds.Count - 1) * 14) / 2 + chip / 2, chipY = 104;
        var chips = kinds.Select((k, i) =>
        {
            var f = sheet.Box(chipX + i * (chip + 14), chipY, chip, 46, k.ToString().ToUpperInvariant(), "panel", "line", "soft", Math.Min(24, chip * 0.115));
            (f.Shape, f.Font, f.Pad, f.Name) = ("pill", "semibold", 8, "kind " + k.ToString().ToLowerInvariant());
            return f;
        }).ToList();

        double top = 152, bottom = h - 92, lines = input.Tall ? 130 : 170, gap = 96;
        var answer = (Heads: (IReadOnlyList<GridHead>)runs[0].Columns.Select((c, i) => new GridHead(c, Right: AllNumbers(runs.SelectMany(r => r.Made.Select(m => m.Cells[i]))))).ToList(), Rows: (IReadOnlyList<IReadOnlyList<Datum>>)runs.SelectMany(r => r.Made.Select(m => m.Cells)).ToList(), Most: most);
        var asked = new[] { a, b }.Select(t => (Heads: HeadsOf(t, t.Numbers, types: false), Rows: (IReadOnlyList<IReadOnlyList<Datum>>)t.Rows, Most: (double)t.Rows.Count)).ToList();
        double size = 31;
        GridFit fitA, fitB, fitR;
        double rowsAB = asked.Max(x => x.Most);
        if (input.Tall)
        {
            size = Math.Min(size, (bottom - top - 40) / ((rowsAB + most) * 1.86 + 2 * (1.95 + 1.75)));
            for (int pass = 0; pass < 2; pass++) size = GridFit.Share(asked, w - lines - 2 * GridFit.SignsOf(size), 9999, size)[0].Size;
            size = GridFit.One(answer.Heads, answer.Rows, most, w - 40, 9999, size).Size;
            var two = GridFit.Share(asked, w - lines - 2 * GridFit.SignsOf(size), 9999, size);
            (fitA, fitB, fitR) = (two[0], two[1], GridFit.One(answer.Heads, answer.Rows, most, w - 40, 9999, size, 1.7));
        }
        else
        {
            var all = asked.Append(answer).ToList();
            for (int pass = 0; pass < 2; pass++) size = GridFit.Share(all, w - lines - gap - 2 * GridFit.SignsOf(size), bottom - top - GridFit.Title(size), size)[0].Size;
            var three = GridFit.Share(all, w - lines - gap - 2 * GridFit.SignsOf(size), 9999, size);
            (fitA, fitB, fitR) = (three[0], three[1], three[2]);
        }
        double signs = GridFit.SignsOf(size), pair = fitA.Width + lines + fitB.Width + 2 * signs;
        double x = (w - pair - (input.Tall ? 0 : gap + fitR.Width)) / 2 + signs;
        double tall = Math.Max(fitA.High(rowsAB), input.Tall ? 0 : fitR.High(most)) + GridFit.Title(size), y = input.Tall ? top : top + Math.Max(0, Math.Min(50, (bottom - top - tall) / 2));
        var left = new Grid(sheet, a.Name, x, y, fitA, asked[0].Heads, a.Name);
        var right = new Grid(sheet, b.Name, x + fitA.Width + lines, y, fitB, asked[1].Heads, b.Name, signsRight: true);
        string N(int i) => i.ToString(CultureInfo.InvariantCulture);
        for (int r = 0; r < a.Rows.Count; r++) left.Row(N(r), Enumerable.Range(0, a.Columns.Count).Select(c => a.At(r, c)).ToList(), r);
        for (int r = 0; r < b.Rows.Count; r++) right.Row(N(r), Enumerable.Range(0, b.Columns.Count).Select(c => b.At(r, c)).ToList(), r);
        var result = new Grid(sheet, "result", input.Tall ? (w - fitR.Width) / 2 : right.Right + signs + gap, input.Tall ? left.Bottom(rowsAB) + 40 : y, fitR, answer.Heads, "Result");

        var takes = kinds.Select((k, i) => (i == 0 ? 1.0 + Math.Min(1.2, pairs.Count * 0.14) : 0.4) + (k == JoinKind.Cross ? 1.6 : 1.1)).ToList();
        var times = Stages(v, input, takes);
        var note = NoteLine(sheet, w, h - 42);
        Figure? typed = null;
        // Lines between the rows that match.
        for (int k = 0; k < pairs.Count; k++)
        {
            var link = sheet.Link(left.Rows[N(pairs[k].A)].Body, right.Rows[N(pairs[k].B)].Body, "curve", "accent", 3.5, "none");
            (link.FromSide, link.ToSide, link.Tail, link.Name) = ("right", "left", "none", $"match {pairs[k].A}-{pairs[k].B}");
            link.Show(times[0] + 0.3 + k * Math.Min(0.14, 1.2 / pairs.Count), "draw", 0.4);
        }
        result.Come(times[0] + 0.6);
        Figure? more = null, none = null;
        double end = 0;
        for (int k = 0; k < kinds.Count; k++)
        {
            var (kind, run) = (kinds[k], runs[k]);
            double t = times[k];
            double? until = k + 1 < kinds.Count ? times[k + 1] : null;
            typed?.Hide(t, 0.2);
            typed = sheet.Code(30, 36, w - 60, Line(kind), "sql", lineSize);
            (typed.Ink, typed.Layer, typed.Name) = ("#E2E8F0", 2, "line " + kind.ToString().ToLowerInvariant());
            typed.Show(t, "fade", 0.3);
            chips[k].Paint(t, "accent-soft", "accent", "ink", 3).Say(t + 0.5, $"{kind.ToString().ToUpperInvariant()}: {Rows(run.Kept.Count)}");
            if (until is { } done) chips[k].Paint(done, "panel", "line", "ink", 2);
            void State(Grid g, int row, bool met, bool kept)
            {
                var one = g.Rows[N(row)];
                one.Body.Fade(t, kept ? 1 : 0.36);
                one.Tint(t, !kept ? null : met || kind == JoinKind.Cross ? "accent" : "info");
                one.NoSign(t);
                if (!kept) one.Sign(t + 0.1, null, "cross", "bad");
                else if (!met && kind != JoinKind.Cross) one.Sign(t + 0.1, null, "plus", "info");
            }
            for (int r = 0; r < a.Rows.Count; r++) State(left, r, pairs.Any(p => p.A == r), kind is JoinKind.Left or JoinKind.Full or JoinKind.Cross || pairs.Any(p => p.A == r));
            for (int r = 0; r < b.Rows.Count; r++) State(right, r, pairs.Any(p => p.B == r), kind is JoinKind.Right or JoinKind.Full or JoinKind.Cross || pairs.Any(p => p.B == r));
            if (kind == JoinKind.Cross)
                for (int i = 0; i < a.Rows.Count; i++)
                    for (int j = 0; j < b.Rows.Count; j++)
                    {
                        if (pairs.Contains((i, j))) continue;
                        var link = sheet.Link(left.Rows[N(i)].Body, right.Rows[N(j)].Body, "curve", "soft", 1.6, "none");
                        (link.FromSide, link.ToSide) = ("right", "left");
                        link.Show(t + 0.2 + i * 0.12, "draw", 0.4);
                        if (until is { } over) link.Hide(over);
                    }
            double fill = t + (k == 0 ? takes[0] - 1.0 : 0.35);
            var shown = run.Kept.Take(Shown(run)).ToList();
            foreach (var (id, row) in result.Rows.ToList()) if (shown.All(r => r.Id != id)) { row.Body.Hide(t + 0.1, 0.25); result.Rows.Remove(id); }
            more?.Hide(t, 0.2);
            none?.Hide(t, 0.2);
            (more, none) = (null, null);
            for (int r = 0; r < shown.Count; r++)
            {
                if (result.Rows.TryGetValue(shown[r].Id, out var there)) { there.Go(t + 0.2, r, 0.45); continue; }
                var row = result.Row(shown[r].Id, run.Made[r].Cells, r);
                row.Body.Show(fill + r * 0.06, input.Tall ? "rise" : "left", 0.4);
                if (kind != JoinKind.Cross && shown[r].From.Any(f => f < 0)) row.Tint(fill, "info", 0.01);
            }
            if (Cut(run)) (more = result.More(run.Kept.Count - shown.Count, shown.Count)).Show(fill + 0.5);
            if (run.Kept.Count == 0) none = None(sheet, result, fill + 0.2);
            string said = kind switch
            {
                JoinKind.Inner => "INNER JOIN: only the rows that have a match.",
                JoinKind.Left => $"LEFT JOIN: every row of {a.Name}. Without a match the rest is NULL.",
                JoinKind.Right => $"RIGHT JOIN: every row of {b.Name}. Without a match the rest is NULL.",
                JoinKind.Full => "FULL JOIN: every row of both tables, with NULL where there is no match.",
                _ => $"CROSS JOIN: every row with every row, {a.Rows.Count} × {b.Rows.Count}.",
            };
            note.Say(t, NoteOf(v, k, said));
            end = Math.Max(end, t + takes[k]);
        }
        return new FigurePlan(sheet) { Steps = times, End = Math.Max(end, sheet.Last) };
    }
}
