using System.Globalization;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>A commit message as it is written, with the checks people agree on.</summary>
public sealed class HistoryMessage
{
    /// <summary>The shape a message should have ("&lt;kind&gt;: &lt;what it does&gt;"): seen faintly until it is written over.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string> Template { get; set; } = new();
    /// <summary>The message: its first line, an empty one, then the rest.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string> Lines { get; set; } = new();
    /// <summary>A first line that is written first and is too long; the real one then takes its place.</summary>
    public string? First { get; set; }
    /// <summary>How many letters the first line should have at most, and any line.</summary>
    public int Limit { get; set; } = 50;
    public int Most { get; set; } = 72;
    public Moment? FirstAt { get; set; }
    /// <summary>When the first line is put right.</summary>
    public Moment? RightAt { get; set; }
    public Moment? RestAt { get; set; }
}

public sealed partial class HistoryFamily
{
    /// <summary>How a check of a message comes out.</summary>
    internal enum Sign { Good, Warn, Bad }

    /// <summary>The first line's length against what it should be: good, a little long, or too long.</summary>
    internal static Sign FirstLineSign(string line, int limit, int most) => Letters(line) <= limit ? Sign.Good : Letters(line) <= most ? Sign.Warn : Sign.Bad;

    /// <summary>The letters a reader counts: an accent or an emoji is one.</summary>
    internal static int Letters(string line) => new StringInfo(line.TrimEnd()).LengthInTextElements;

    /// <summary>The checks of a whole message, each with how it comes out.</summary>
    internal static IReadOnlyList<(string Says, Sign Sign)> Checks(HistoryMessage m, string first)
    {
        var made = new List<(string, Sign)>
        {
            ($"First line: at most {m.Limit}", FirstLineSign(first, m.Limit, m.Most)),
            ("No full stop at its end", first.TrimEnd().EndsWith('.') && !first.TrimEnd().EndsWith("...", StringComparison.Ordinal) ? Sign.Bad : Sign.Good),
        };
        if (m.Lines.Count > 1)
        {
            made.Add(("Second line is empty", m.Lines[1].Trim().Length == 0 ? Sign.Good : Sign.Bad));
            made.Add(($"Other lines: at most {m.Most}", m.Lines.Skip(1).All(l => Letters(l) <= m.Most) ? Sign.Good : Sign.Bad));
        }
        return made;
    }

    private static IEnumerable<string> MessageProblems(HistoryMessage m)
    {
        if (m.Lines.Count == 0 || m.Lines[0].Trim().Length == 0) { yield return "\"message\" needs \"lines\": [\"Add a menu to every page\"] (then an empty line and the rest, when there is more to say)."; yield break; }
        if (m.Lines.Count > 14 || m.Template.Count > 14) yield return "\"message\": keep to 14 lines.";
        if (m.Limit is < 20 or > 100 || m.Most < m.Limit || m.Most > 100) yield return "\"message\": \"limit\" (usually 50) and \"most\" (usually 72) are numbers of letters from 20 to 100, \"most\" not below \"limit\".";
        foreach (var line in m.Lines.Concat(m.Template).Append(m.First ?? "").Where(l => l.Length > 92)) { yield return $"\"message\": \"{Cut(line, 40)}\" has {line.Length} letters: at most 92 can be shown."; break; }
        if (m.First is { } first && FirstLineSign(first, m.Limit, m.Most) == Sign.Good && !first.TrimEnd().EndsWith('.')) yield return $"\"message\": \"first\" is a first line that is not good yet (too long): this one has {Letters(first)} letters, so leave it out.";
    }

    private static string DescribeMessage(HistoryMessage m) =>
        $"A commit message is written: “{m.Lines[0].Trim()}” ({Letters(m.Lines[0])} letters{(m.First is { } f ? $", in place of a first one of {Letters(f)}" : "")})" + (m.Lines.Count > 1 ? $", then: {string.Join(" ", m.Lines.Skip(1).Where(l => l.Trim().Length > 0).Select(l => l.Trim()))}" : ".");

    private static ScenePlan PlanMessage(HistoryMessage m, PlanInput input)
    {
        bool tall = input.Tall;
        int longest = Math.Max(m.Most + 2, m.Lines.Concat(m.Template).Append(m.First ?? "").Max(l => l.Length)), rows = Math.Max(Math.Max(m.Lines.Count, m.Template.Count), 3);
        // The message over the whole width, since its lines are long; under it the count of letters and the checks.
        double w = tall ? 900 : 1160, size = Math.Min(26, (w - 40) / (longest * FigureKit.CodeLetter)), lineHigh = size * FigureKit.CodeLine;
        var checks = Checks(m, m.Lines[0]);
        int across = tall ? 1 : 2;
        double text = tall ? 28 : 24, checkHigh = tall ? 52 : 54, countW = tall ? 380 : 400;
        double editorHigh = 42 + 28 + (rows + 1.2) * lineHigh, sideTop = editorHigh + 26, sideHigh = Math.Max(168, 36 + (checks.Count + across - 1) / across * checkHigh);
        var sheet = new FigureSheet(w, sideTop + sideHigh);
        var panel = sheet.CodeWindow(0, 0, w, editorHigh, Array.Empty<string>(), null, "Commit message", size, false, rows, longest);
        // Where the first line should end, and where any line should.
        double floor = editorHigh;
        foreach (var (at, name) in new[] { (m.Limit, "limit"), (m.Most, "most") }.Distinct())
        {
            double x = panel.X(at);
            var edge = sheet.Line(x, 42, x, floor - 38, "#64748B", 2).On(panel.Window);
            (edge.Dashed, edge.Layer, edge.Name) = (true, 1, name + " line");
            sheet.Label(x, floor - 20, 60, at.ToString(CultureInfo.InvariantCulture), 20, "#94A3B8", "center", "code").On(panel.Window).Layer = 1;
        }
        Figure Line(int row, string text, string ink, string name)
        {
            var f = sheet.Code(panel.Left, panel.Y(row), panel.Width, text, "", size).On(panel.Window);
            (f.Ink, f.Layer, f.H, f.Name) = (ink, 2, lineHigh, name);
            return f;
        }
        var ghosts = m.Template.Select((t, k) => Line(k, t, "#64748B", $"template {k + 1}")).ToList();

        // The steps: the first line; the first line put right; the rest.
        bool wrong = m.First is not null, more = m.Lines.Count > 1;
        double Takes(string text) => Math.Clamp(text.Length * 0.055, 0.4, 4.0);
        var given = new List<Moment?> { m.FirstAt };
        var takes = new List<double> { Takes(m.First ?? m.Lines[0]) + 0.6 };
        if (wrong) { given.Add(m.RightAt); takes.Add(Takes(m.Lines[0]) + 1.0); }
        if (more) { given.Add(m.RestAt); takes.Add(m.Lines.Skip(1).Sum(l => Takes(l) * 0.7 + 0.1) + 0.6); }
        var times = input.Steps(given, takes, start: 0.9);
        var keys = new List<double>();
        var others = new List<(double, KeyKind)>();
        void Type(Figure f, string text, double at, double seconds)
        {
            f.Show(at, "type", seconds);
            for (int k = 0; k < text.Length; k++)
            {
                double when = at + seconds * k / text.Length;
                if (text[k] == ' ') others.Add((when, KeyKind.Space)); else keys.Add(when);
            }
        }
        // How many letters the first line has at a moment.
        var typed = new List<(double At, double Seconds, int From, int To)>();
        double end;
        string start = m.First ?? m.Lines[0];
        double at0 = times[0], took = Takes(start);
        if (ghosts.Count > 0) ghosts[0].Hide(at0 - 0.05, 0.2);
        var firstLine = Line(0, start, "#F1F5F9", wrong ? "first try" : "message 1");
        Type(firstLine, start, at0, took);
        typed.Add((at0, took, 0, Letters(start)));
        double known = at0 + took + 0.15;
        end = known + 0.5;
        if (wrong)
        {
            double t = times[1];
            firstLine.Hide(t, 0.25);
            typed.Add((t, 0.25, Letters(start), 0));
            var right = Line(0, m.Lines[0], "#F1F5F9", "message 1");
            Type(right, m.Lines[0], t + 0.4, Takes(m.Lines[0]));
            typed.Add((t + 0.4, Takes(m.Lines[0]), 0, Letters(m.Lines[0])));
            end = t + 0.4 + Takes(m.Lines[0]) + 0.6;
        }
        double restKnown = end;
        if (more)
        {
            double t = times[^1];
            foreach (var g in ghosts.Skip(1)) g.Hide(t - 0.05, 0.25);
            for (int k = 1; k < m.Lines.Count; k++)
            {
                double seconds = m.Lines[k].Length == 0 ? 0.15 : Takes(m.Lines[k]) * 0.7;
                if (m.Lines[k].Length > 0) Type(Line(k, m.Lines[k], "#CBD5E1", $"message {k + 1}"), m.Lines[k], t, seconds);
                others.Add((t + seconds, KeyKind.Enter));
                t += seconds + 0.1;
            }
            restKnown = t + 0.1;
            end = restKnown + 0.5;
        }
        else foreach (var g in ghosts.Skip(1)) g.Hide(end - 0.2, 0.3);

        // The count of the first line's letters, large, and the checks under it.
        var side = sheet.Area(0, sideTop, w, sideHigh, "", "panel", "line");
        side.Corner = 14;
        double middle = sideTop + sideHigh / 2;
        sheet.Label(countW / 2 + 6, middle - 54, countW - 30, "Letters in the first line", 23, "soft", "center", "semibold");
        var count = sheet.Label(countW / 2 + 6, middle, countW - 30, "", 58, "ink", "center", "bold");
        count.Name = "count";
        count.Words = t =>
        {
            double n = 0;
            foreach (var (at, seconds, from, to) in typed) if (t >= at) n = from + (to - from) * Math.Clamp((t - at) / seconds, 0, 1);
            return ((int)Math.Floor(n + 1e-6)).ToString(CultureInfo.InvariantCulture);
        };
        // The room for the first line fills up; the mark is where it should end.
        double barLeft = 36, barW = countW - 60, barY = middle + 52, share = m.Most * 1.15;
        var track = sheet.Area(barLeft, barY - 6, barW, 12, "", "head", "none");
        track.Corner = 6;
        var fill = sheet.Area(barLeft, barY - 6, 1, 12, "", "good", "none");
        (fill.Corner, fill.Name, fill.Layer) = (6, "bar", 1);
        var mark = sheet.Line(barLeft + barW * m.Limit / share, barY - 13, barLeft + barW * m.Limit / share, barY + 13, "ink", 3);
        mark.Layer = 2;
        void Paint(Figure f, double at, string colour, bool words) { if (words) f.Paint(at, ink: colour, seconds: 0.15); else f.Paint(at, fill: colour, seconds: 0.15); }
        foreach (var (at, seconds, from, to) in typed)
        {
            double wide = Math.Max(1, barW * Math.Min(1, to / share));
            fill.Move(at, barLeft + wide / 2, seconds: seconds, ease: Ease.Line).Resize(at, wide, seconds: seconds);
            foreach (var (figure, words) in new[] { (count, true), (fill, false) })
            {
                if (to > from)
                {
                    Paint(figure, at, "good", words);
                    if (to > m.Limit) Paint(figure, at + seconds * m.Limit / to, "warn", words);
                    if (to > m.Most) Paint(figure, at + seconds * m.Most / to, "bad", words);
                }
            }
        }
        var before = Checks(m, start);
        for (int k = 0; k < checks.Count; k++)
        {
            // One under another, the first line's first: two columns where there is room.
            int down = (checks.Count + across - 1) / across;
            double one = (w - countW - 30) / across, left = countW + 30 + k / down * one, y = middle + (k % down - (down - 1) / 2.0) * checkHigh;
            var says = sheet.Label(left + 50, y, one - 60, checks[k].Says, text, "soft", "left");
            says.Name = $"check {k + 1}";
            var wait = sheet.Box(left + 20, y, 20, 20, "", "none", "line");
            wait.Shape = "circle";
            double when = k < 2 ? known : restKnown;
            wait.Hide(when, 0.15);
            Figure Mark(Sign sign, double at)
            {
                string name = sign == Sign.Good ? "tick" : sign == Sign.Warn ? "warning" : "cross", colour = sign == Sign.Good ? "good" : sign == Sign.Warn ? "warn" : "bad";
                var icon = sheet.Icon(left + 20, y, 32, name, colour);
                icon.Name = $"check {k + 1} {sign.ToString().ToLowerInvariant()}";
                icon.Show(at + k % 2 * 0.15, "pop");
                return icon;
            }
            says.Paint(when, ink: "ink");
            if (k < 2 && wrong && before[k].Sign != checks[k].Sign)
            {
                Mark(before[k].Sign, known).Hide(times[1], 0.2);
                double again = times[1] + 0.4 + Takes(m.Lines[0]) + 0.15;
                Mark(checks[k].Sign, again);
            }
            else Mark(checks[k].Sign, when);
        }
        return new FigurePlan(sheet) { Steps = times, Keys = keys, OtherKeys = others, End = end + 0.3 };
    }
}
