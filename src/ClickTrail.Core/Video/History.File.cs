using System.Globalization;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>One file at each of the commits that changed it.</summary>
public sealed class HistoryVersions
{
    /// <summary>The file's name; with "repository", its path in it.</summary>
    public string Name { get; set; } = "";
    public string? Language { get; set; }
    /// <summary>The oldest first; read from the repository when it is given.</summary>
    public List<HistoryVersion> Versions { get; set; } = new();
}

public sealed class HistoryVersion
{
    public Moment? At { get; set; }
    /// <summary>The commit's id.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Commit { get; set; }
    public string Message { get; set; } = "";
    public string? By { get; set; }
    /// <summary>"12 May", as it is to be read.</summary>
    [JsonConverter(typeof(TextConverter))] public string? When { get; set; }
    [JsonConverter(typeof(LinesConverter))] public List<string> Lines { get; set; } = new();
}

public sealed partial class HistoryFamily
{
    private const int MostVersions = 8;

    /// <summary>The versions as they are shown: the author's, or those of the repository (the moments stay the author's).</summary>
    internal static (IReadOnlyList<HistoryVersion> Versions, string? Fault) VersionsOf(History h)
    {
        var f = h.File!;
        if (string.IsNullOrWhiteSpace(h.Repository)) return (f.Versions, null);
        var (read, fault) = RealRepository.ReadFile(h.Repository, f.Name, Math.Min(h.Commits ?? 4, MostVersions));
        return (read.Select((v, k) => new HistoryVersion { Commit = v.Commit, Message = v.Message, When = v.Date, Lines = v.Lines.ToList(), At = k < f.Versions.Count ? f.Versions[k].At : null }).ToList(), fault);
    }

    private static IEnumerable<string> FileProblems(History h)
    {
        var f = h.File!;
        bool real = !string.IsNullOrWhiteSpace(h.Repository);
        if (string.IsNullOrWhiteSpace(f.Name)) { yield return "\"file\" needs its \"name\"."; yield break; }
        if (h.Commits is < 1 or > MostVersions) yield return $"\"commits\" is how many of the file's last versions are read: 1 to {MostVersions}.";
        if (real)
        {
            if (f.Versions.Any(v => v.Lines.Count > 0)) yield return "\"file\": with \"repository\" the versions are read from it, so leave out their \"lines\".";
            if (!Path.IsPathFullyQualified(h.Repository!)) yield break;
        }
        else if (f.Versions.Count == 0) { yield return "\"file\" needs \"versions\": [{ \"message\": \"First page\", \"lines\": [\"let a = 1\"] }] (or \"repository\", to read them)."; yield break; }
        var (versions, fault) = VersionsOf(h);
        if (fault is not null) { yield return fault + "."; yield break; }
        if (versions.Count > MostVersions) yield return $"\"file\" has {versions.Count} versions: keep to {MostVersions}.";
        for (int k = 0; k < versions.Count; k++)
        {
            if (versions[k].Lines.Count == 0) yield return $"\"file\": version {k + 1} has no \"lines\".";
            else if (versions[k].Lines.Count > 4000) yield return $"\"file\": version {k + 1} has {versions[k].Lines.Count} lines: at most 4000.";
            else if (k > 0 && versions[k].Lines.SequenceEqual(versions[k - 1].Lines) && !real) yield return $"\"file\": version {k + 1} is the same as the one before it, so it is not a version of its own.";
        }
    }

    private static string? DescribeFile(History h)
    {
        var (versions, fault) = VersionsOf(h);
        if (fault is not null || versions.Count == 0) return null;
        var said = versions.Select((v, k) =>
        {
            if (k == 0) return $"“{v.Message}” ({Count(v.Lines.Count, "line")})";
            var change = CodeDiff.Of(versions[k - 1].Lines, v.Lines);
            return $"“{v.Message}” ({Count(change.Count(l => l.Kind == DiffKind.Added), "line")} added, {change.Count(l => l.Kind == DiffKind.Removed)} taken out)";
        });
        return $"The file {h.File!.Name} at {Count(versions.Count, "commit")}: {string.Join("; ", said)}.";
    }

    /// <summary>A line of the file, followed through its versions: the row it stands in in each (−1 when it is not there).</summary>
    private sealed class FollowedLine
    {
        public required string Text;
        public required int[] Row;
        public Figure? Figure;
    }

    private static ScenePlan PlanFile(History h, PlanInput input)
    {
        var (versions, fault) = VersionsOf(h);
        if (fault is not null || versions.Count == 0)
        {
            var empty = new FigureSheet(input.Tall ? 900 : 1400, 300);
            empty.Label(empty.Width / 2, 150, empty.Width - 60, fault ?? "It has no versions.", 32, "bad", "center", "regular", 4).Name = "fault";
            return new FigurePlan(empty) { End = 0.5, Notes = fault is null ? Array.Empty<string>() : new[] { fault } };
        }
        bool tall = input.Tall;
        int count = versions.Count;
        // Lines that stay are the same figures all the way, so what moves is seen to move.
        var lines = versions[0].Lines.Select((t, k) => { var l = new FollowedLine { Text = t, Row = Enumerable.Repeat(-1, count).ToArray() }; l.Row[0] = k; return l; }).ToList();
        var now = lines.ToList();
        var added = new List<int>[count];
        var removed = new List<FollowedLine>[count];
        (added[0], removed[0]) = (new(), new());
        for (int v = 1; v < count; v++)
        {
            var next = new List<FollowedLine>();
            (added[v], removed[v]) = (new(), new());
            int from = 0;
            foreach (var d in CodeDiff.Of(versions[v - 1].Lines, versions[v].Lines))
            {
                if (d.Kind == DiffKind.Removed) { removed[v].Add(now[from++]); continue; }
                FollowedLine line;
                if (d.Kind == DiffKind.Same) line = now[from++];
                else { line = new FollowedLine { Text = d.Text, Row = Enumerable.Repeat(-1, count).ToArray() }; lines.Add(line); added[v].Add(next.Count); }
                line.Row[v] = next.Count;
                next.Add(line);
            }
            now = next;
        }

        // The window is as wide as its lines need, so that a short file is seen large.
        double listW = tall ? 900 : 440, gap = 30, size = tall ? 32 : 28, least = tall ? 19 : 20.5;
        int all = versions.Max(v => v.Lines.Count), rows = Math.Min(all, tall ? 22 : 18), widest = versions.Max(v => v.Lines.Max(l => l.Length));
        double before = Listing.Before(all, true);
        double codeW = tall ? 900 : Math.Clamp((widest + before) * size * FigureKit.CodeLetter + 48, 760, 1160), w = tall ? 900 : listW + gap + codeW;
        int longest = Math.Min(widest, (int)((codeW - 40) / (least * FigureKit.CodeLetter)) - (int)Math.Ceiling(before));
        double listHigh = tall ? 190 : 0, codeTop = tall ? listHigh + 20 : 0, room = tall ? 840 : Math.Min(790, w * 820 / 1700);
        size = Math.Min(Listing.Fit(codeW, size, longest, before), (Math.Max(room, 620) - 42 - 28) / (rows * FigureKit.CodeLine));
        double codeHigh = Math.Max(tall ? 0 : Math.Min(room, count * 124), 42 + 28 + rows * size * FigureKit.CodeLine);
        var sheet = new FigureSheet(w, codeTop + codeHigh);
        var panel = new Listing(sheet, tall ? 0 : listW + gap, codeTop, codeW, codeHigh, h.File!.Language, h.File.Name, size, rows, longest, before, true, all > rows);

        // A long file is seen a window at a time: the first line that is seen in each version (the file's own first line to
        // start with), and the one where the change that makes the version is seen in the version before it.
        int[] top = new int[count], look = new int[count];
        var notes = new List<string>();
        for (int v = 1; v < count; v++)
        {
            int was = versions[v - 1].Lines.Count, n = versions[v].Lines.Count;
            var old = removed[v].Select(l => l.Row[v - 1]).ToList();
            // Everything before the first change stands in the same rows in both.
            int from = Math.Min(old.Count > 0 ? old[0] : int.MaxValue, added[v].Count > 0 ? added[v][0] : int.MaxValue);
            if (from == int.MaxValue) { (look[v], top[v]) = (top[v - 1], Math.Clamp(top[v - 1], 0, Math.Max(0, n - rows))); continue; }
            look[v] = Over(top[v - 1], from, old, was);
            top[v] = Over(look[v], from, added[v], n);
            int hidden = old.Count(r => !In(r - look[v])) + added[v].Count(r => !In(r - top[v]));
            if (hidden > 0) notes.Add($"{hidden} of the lines that change in version {v + 1} are out of sight: {rows} lines are seen at once. Make two versions of it, or show a shorter file.");
        }
        bool In(int row) => row >= 0 && row < rows;
        // The window stays where it is when the lines that change can be seen there.
        int Over(int stays, int from, IReadOnlyList<int> changed, int n)
        {
            int run = 0;
            while (run < changed.Count && changed[run] == from + run) run++;
            int last = from + Math.Clamp(run, 1, Math.Max(1, rows * 3 / 4)) - 1;
            return n <= rows ? 0 : from >= stays && last < stays + rows && stays <= n - rows ? stays : Math.Clamp(from - rows / 4, 0, n - rows);
        }
        const double Going = 0.55;
        double At(int row) => panel.Y(Math.Clamp(row, -rows - 2, 2 * rows + 2));
        // From where lines stand in one version, seen from its line "first", to where they stand in another. All go the same
        // way, as when somebody scrolls: what comes in waits just outside, and from far off the way is only a window long.
        void Slide(int v, int first, int then, int next, double at)
        {
            foreach (var l in lines.Where(l => l.Figure is not null && l.Row[v] >= 0 && l.Row[then] >= 0))
            {
                int from = l.Row[v] - first, to = l.Row[then] - next, way = Math.Clamp(to - from, -rows - 1, rows + 1);
                if (way == 0 || !In(from) && !In(to)) continue;
                if (!In(from)) l.Figure!.Move(at, y: At(to - way), seconds: 0);
                l.Figure!.Move(at, y: At(from + way == to || !In(from) ? to : from + way), seconds: Going - 0.1);
            }
        }
        foreach (var l in lines)
        {
            int born = Array.FindIndex(l.Row, r => r >= 0);
            if (!Enumerable.Range(0, count).Any(v => l.Row[v] >= 0 && (In(l.Row[v] - top[v]) || v + 1 < count && In(l.Row[v] - look[v + 1])))) continue;
            l.Figure = panel.Line(0, Cut(l.Text, longest), $"code {born + 1}.{l.Row[born] + 1}");
            l.Figure.Y = At(l.Row[born] - top[born]);
        }
        var numbers = Enumerable.Range(0, rows).Select(r => panel.Number(r, top[0] + r < versions[0].Lines.Count ? top[0] + r + 1 : null)).ToList();
        // They stand still beside lines that scroll, so they go first, and come back when the lines have come to rest.
        void Renumber(int first, int v, double at, double without = 0)
        {
            for (int r = 0; r < rows; r++)
            {
                string says = first + r < versions[v].Lines.Count ? (first + r + 1).ToString(CultureInfo.InvariantCulture) : "";
                if (numbers[r].LastText == says) continue;
                if (without > 0) numbers[r].Say(at, "", 0.12);
                numbers[r].Say(at + without, says);
            }
        }
        double Goes(int v) => look[v] != top[v - 1] ? Going : 0;

        // The commits: a list with the one that is seen lit (wide), or the one card and a row of dots (upright).
        double each = tall ? 0 : Math.Min(132, codeHigh / count), listTop = tall ? 0 : (codeHigh - each * count) / 2;
        var times = input.Steps(versions.Skip(1).Select(v => v.At).ToList(), Enumerable.Range(1, count - 1).Select(v => Goes(v) + (removed[v].Count > 0 ? 1.4 : 0.6) + 0.9).ToList());
        double When(int v) => v == 0 ? 0 : times[v - 1];
        var cards = new List<Figure>();
        if (!tall && count > 1) sheet.Line(24, listTop + each / 2, 24, listTop + each * (count - 0.5), "line", 4).Layer = -1;
        if (tall && count > 1) sheet.Line(450 - (count - 1) * 28, 20, 450 + (count - 1) * 28, 20, "line", 4).Layer = -1;
        for (int v = 0; v < count; v++)
        {
            double x = tall ? 0 : 52, cardTop = tall ? 44 : listTop + v * each + 5, cardW = tall ? 900 : listW - 52, cardHigh = tall ? 146 : each - 10, y = cardTop + cardHigh / 2;
            var dot = tall ? sheet.Box(450 + (v - (count - 1) / 2.0) * 56, 20, 26, 26, "", "head", "line") : sheet.Box(24, y, 26, 26, "", "head", "line");
            (dot.Shape, dot.Name) = ("circle", $"dot {v + 1}");
            var card = sheet.Area(x, cardTop, cardW, cardHigh, "", "panel", "line");
            (card.Corner, card.Name) = (12, $"commit {v + 1}");
            cards.Add(card);
            var one = versions[v];
            bool roomy = cardHigh > 100;
            string who = string.Join(", ", new[] { one.By, one.When }.Where(p => !string.IsNullOrWhiteSpace(p)));
            double headY = cardTop + (roomy ? 26 : 22), small = tall ? 25 : 20.5, k = small / 20.5;
            // Its id (or its place in the list), who and when; then its message; what it added and took out at the end.
            Put(sheet.Label(x + 16, headY, 118 * k, one.Commit is { Length: > 0 } id ? Cut(id, 9) : $"Version {v + 1}", small, "accent", "left", one.Commit is null ? "semibold" : "code"), $"id {v + 1}");
            if (who.Length > 0) Put(sheet.Label(x + 16 + 118 * k, headY, cardW - 32 - 118 * k - (v > 0 ? 100 * k : 0), Shorten(who, cardW - 32 - 118 * k - (v > 0 ? 100 * k : 0), small, 1), small, "soft", "left"), $"who {v + 1}");
            if (v > 0)
            {
                Put(sheet.Label(x + cardW - 14 - 50 * k, headY, 48 * k, $"+{added[v].Count}", small, added[v].Count > 0 ? "good" : "soft", "right", "semibold"), $"added {v + 1}");
                Put(sheet.Label(x + cardW - 14, headY, 48 * k, $"−{removed[v].Count}", small, removed[v].Count > 0 ? "bad" : "soft", "right", "semibold"), $"removed {v + 1}");
            }
            int said = roomy ? 2 : 1;
            double wordsHigh = cardHigh - (roomy ? 52 : 44), wordsSize = tall ? 30 : 23;
            var message = sheet.Label(x + 16, cardTop + cardHigh - wordsHigh / 2 - 6, cardW - 32, Shorten(FirstLine(one.Message), cardW - 32, wordsSize, said), wordsSize, "ink", "left", "semibold", said);
            Put(message, $"message {v + 1}");
            void Put(Figure f, string name) { f.On(card); (f.Layer, f.Name) = (1, name); }

            double comes = When(v), goes = v + 1 < count ? When(v + 1) : double.PositiveInfinity;
            if (tall)
            {
                // One goes before the next one comes, so that their words are never over each other.
                if (v > 0) card.Show(comes, "fade", 0.3);
                if (goes < double.PositiveInfinity) card.Hide(goes - 0.16, 0.15);
            }
            else if (v > 0) { card.Opacity = 0.45; card.Fade(comes, 1, 0.3); }
            if (v == 0) (card.Edge, card.Thick, dot.Fill) = ("accent", 3, "accent"); else { card.Paint(comes, edge: "accent", thick: 3); dot.Paint(comes, "accent"); }
            if (goes < double.PositiveInfinity) { card.Paint(goes, edge: "line", thick: 2); dot.Paint(goes, "soft"); }
        }

        // From one version to the next: what goes is marked and goes, the rest closes up, what comes is marked.
        var marks = new List<Figure>();
        double end = 0.8;
        for (int v = 1; v < count; v++)
        {
            double t = times[v - 1];
            // Marks stay at their rows, so they are gone before the lines scroll away under them.
            foreach (var m in marks) m.Hide(t, Goes(v) > 0 ? 0.1 : 0.25);
            marks.Clear();
            // Where the change is somewhere else in a long file, the window goes there first.
            if (Goes(v) > 0)
            {
                Slide(v - 1, top[v - 1], v - 1, look[v], t + 0.1);
                Renumber(look[v], v - 1, t, Going - 0.15);
                t += Going;
            }
            double close = t + (removed[v].Count > 0 ? 1.0 : 0.15), open = close + (removed[v].Count > 0 || added[v].Count > 0 ? 0.4 : 0);
            foreach (var l in removed[v].Where(l => l.Figure is not null))
            {
                int row = l.Row[v - 1] - look[v];
                if (In(row)) foreach (var m in Mark(row, 1, false, t, $"removed {v + 1}")) m.Hide(close, 0.3);
                l.Figure!.Hide(close, 0.3);
            }
            Slide(v - 1, look[v], v, top[v], close);
            Renumber(top[v], v, close + 0.1);
            int k = 0;
            foreach (var row in added[v])
            {
                var l = lines.First(x => x.Row[v] == row);
                if (l.Figure is null || !In(row - top[v])) { l.Figure?.Show(open); continue; }
                l.Figure.Show(open + Math.Min(k * 0.08, 0.8), "fade", 0.35);
                k++;
            }
            // Lines that stand together share one mark.
            for (int i = 0; i < added[v].Count;)
            {
                int j = i;
                while (j + 1 < added[v].Count && added[v][j + 1] == added[v][j] + 1) j++;
                int first = Math.Max(0, added[v][i] - top[v]), last = Math.Min(rows - 1, added[v][j] - top[v]);
                if (last >= first) marks.AddRange(Mark(first, last - first + 1, true, open, $"added {v + 1}"));
                i = j + 1;
            }
            end = open + Math.Min(k * 0.08, 0.8) + 0.5;
        }
        return new FigurePlan(sheet) { Steps = times, End = end + 0.2, Notes = notes };

        List<Figure> Mark(int row, int many, bool plus, double at, string name)
        {
            var made = new List<Figure> { panel.Tint(row, many, plus ? "good" : "bad", 0.22, "tint " + name) };
            for (int k = 0; k < many; k++) made.Add(panel.Sign(row + k, plus, "sign " + name));
            foreach (var f in made) f.Show(at, "fade", 0.3);
            return made;
        }
    }

    /// <summary>Words cut so that they fit so many lines of a room.</summary>
    private static string Shorten(string text, double room, double size, int lines)
    {
        int most = Math.Max(6, (int)(room / (size * 0.53) * lines * (lines > 1 ? 0.88 : 1)));
        return Cut(text, most);
    }
}
