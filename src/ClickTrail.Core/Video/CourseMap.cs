using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>
/// A course's map: every video as a box in reading order, with an arrow from each video it builds on (what its "needs"
/// names). Drawn as SVG, so it is sharp at any size and its boxes can be links.
/// </summary>
public static class CourseMap
{
    /// <summary>One video on the map: the videos it builds on (from 0), and what it needs that no video here explains.</summary>
    public sealed record Stop(int Index, string Title, IReadOnlyList<int> After, IReadOnlyList<string> Outside);

    /// <summary>What each video builds on: each of its "needs" is found among the titles and the key terms of the videos before it.</summary>
    public static IReadOnlyList<Stop> Of(IReadOnlyList<VideoComposition> videos)
    {
        var made = new List<Stop>();
        for (int v = 0; v < videos.Count; v++)
        {
            var after = new SortedSet<int>();
            var outside = new List<string>();
            foreach (var need in (videos[v].Needs ?? new()).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()))
                if (Finds(videos, v, need) is { } from) after.Add(from); else outside.Add(need);
            made.Add(new Stop(v, (videos[v].PlainTitle ?? $"Video {v + 1}").Trim(), after.ToList(), outside));
        }
        return made;
    }

    private static int? Finds(IReadOnlyList<VideoComposition> videos, int before, string need)
    {
        // "Video 3" and "Lesson 3" are its number.
        if (Regex.Match(need, @"^(?:video|lesson|part)\s+(\d{1,4})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) is { Success: true } m
            && int.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out int n) && n >= 1 && n <= before) return n - 1;
        var word = new Regex(@"(?<!\w)" + Regex.Escape(need) + @"(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // A title that is exactly it, then one that has it, then the video whose terms explain it; the nearest one first.
        foreach (var test in new Func<VideoComposition, bool>[]
        {
            c => (c.PlainTitle ?? "").Trim().Equals(need, StringComparison.OrdinalIgnoreCase),
            c => word.IsMatch(c.PlainTitle ?? ""),
            c => (c.Terms ?? new()).Any(t => t.Term.Trim().Equals(need, StringComparison.OrdinalIgnoreCase)),
        })
            for (int i = before - 1; i >= 0; i--) if (test(videos[i])) return i;
        return null;
    }

    private const double BoxW = 232, BoxH = 78, GapX = 44, Side = 24, Lane = 9, Room = 26;

    /// <param name="links">Where each box leads (null for nowhere).</param>
    public static string Svg(IReadOnlyList<VideoComposition> videos, IReadOnlyList<string?>? links = null, string accent = "#1D4ED8", int first = 1, int across = 4)
    {
        var stops = Of(videos);
        int columns = Math.Clamp(Math.Min(across, stops.Count), 1, 8), rows = (stops.Count + columns - 1) / columns;
        int Row(int i) => i / columns;
        int Column(int i) => i % columns;

        // Arrows: straight to the next box in a row; else down out of the box, along the channel under its row (and
        // through the gap between two columns when rows lie between), and down into the box from above.
        var arrows = stops.SelectMany(s => s.After.Select(a => (From: a, To: s.Index))).ToList();
        // A video that names nothing and starts no new subject follows the one before it: a lighter line shows the order.
        var next = stops.Where(s => s.Index > 0 && s.After.Count == 0 && s.Outside.Count == 0).Select(s => (From: s.Index - 1, To: s.Index)).ToList();
        var all = arrows.Select(a => (a.From, a.To, Light: false)).Concat(next.Select(a => (a.From, a.To, Light: true))).ToList();
        bool Beside(int from, int to) => Row(from) == Row(to) && Column(to) == Column(from) + 1;

        // Each channel (above row r) gives every arrow that runs along it a lane of its own.
        var lanes = new int[rows + 1];
        var gaps = new int[columns + 1];
        var laid = all.Where(a => !Beside(a.From, a.To)).OrderBy(a => a.To).ThenByDescending(a => a.From).Select(a =>
        {
            int leaves = Row(a.From) + 1, enters = Row(a.To);
            // In one row the arrow runs above both boxes; from a row to the next one channel is enough.
            if (leaves > enters) return (a, Up: true, One: lanes[enters]++, Two: -1, Gap: -1, GapLane: 0);
            if (leaves == enters) return (a, Up: false, One: lanes[enters]++, Two: -1, Gap: -1, GapLane: 0);
            int gap = Column(a.To) > Column(a.From) ? Column(a.From) + 1 : Column(a.From) == 0 ? 0 : Column(a.From);
            return (a, Up: false, One: lanes[leaves]++, Two: lanes[enters]++, Gap: gap, GapLane: gaps[gap]++);
        }).ToList();
        var tops = new double[rows + 1];
        double y = 0;
        for (int r = 0; r <= rows; r++)
        {
            y += Math.Max(r == 0 && lanes[0] == 0 ? 12 : Room, Room + Lane * lanes[r]);
            tops[r] = y;
            y += BoxH;
        }
        double X(int i) => Side + Column(i) * (BoxW + GapX);
        double Top(int i) => tops[Row(i)];
        double width = 2 * Side + columns * BoxW + (columns - 1) * GapX, height = tops[rows - 1] + BoxH + Math.Max(16, Room + Lane * lanes[rows]);
        double Channel(int row, int lane) => tops[row] - 13 - Lane * lane - (row < rows ? 0 : 0);
        double GapAt(int gap, int lane) => (gap == 0 ? Side - 6 : Side + gap * (BoxW + GapX) - GapX / 2) + (gap == 0 ? -1 : 1) * Lane * 0.6 * ((lane + 1) / 2) * (lane % 2 == 0 ? 1 : -1);

        var sb = new StringBuilder();
        sb.Append(string.Create(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {width:0.#} {height:0.#}\" width=\"{width:0.#}\" height=\"{height:0.#}\" role=\"img\" font-family=\"Segoe UI, system-ui, sans-serif\">\n"));
        sb.Append("<title>").Append(WebUtility.HtmlEncode(Words(stops, first))).Append("</title>\n");
        sb.Append("<defs><marker id=\"a\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto-start-reverse\"><path d=\"M1 1 9 5 1 9z\" fill=\"").Append(accent).Append("\"/></marker>")
          .Append("<marker id=\"b\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto-start-reverse\"><path d=\"M1 1 9 5 1 9z\" fill=\"#94A3B8\"/></marker></defs>\n");

        void Arrow(string path, bool light) => sb.Append("<path d=\"").Append(path).Append("\" fill=\"none\" stroke=\"").Append(light ? "#94A3B8" : accent).Append("\" stroke-width=\"").Append(light ? "1.5\" stroke-dasharray=\"4 4" : "2").Append("\" marker-end=\"url(#").Append(light ? 'b' : 'a').Append(")\"/>\n");
        foreach (var a in all.Where(a => Beside(a.From, a.To)))
            Arrow(string.Create(CultureInfo.InvariantCulture, $"M{X(a.From) + BoxW:0.#} {Top(a.From) + BoxH / 2:0.#}H{X(a.To) - 2:0.#}"), a.Light);
        // Where several arrows leave or enter one box, each has a place of its own along its edge.
        var used = new Dictionary<(int, bool), int>();
        double Port(int i, bool top)
        {
            int k = used[(i, top)] = used.GetValueOrDefault((i, top)) + 1;
            return X(i) + BoxW / 2 + (k % 2 == 0 ? 1 : -1) * (k / 2) * 22;
        }
        foreach (var (a, up, one, two, gap, gapLane) in laid)
        {
            double x1 = Port(a.From, up), x2 = Port(a.To, true);
            var points = new List<(double X, double Y)>();
            if (up)
            {
                double c = Channel(Row(a.To), one);
                points.AddRange(new[] { (x1, Top(a.From)), (x1, c), (x2, c), (x2, Top(a.To) - 2) });
            }
            else if (two < 0)
            {
                double c = Channel(Row(a.To), one);
                points.AddRange(new[] { (x1, Top(a.From) + BoxH), (x1, c), (x2, c), (x2, Top(a.To) - 2) });
            }
            else
            {
                double c1 = Channel(Row(a.From) + 1, one), g = GapAt(gap, gapLane), c2 = Channel(Row(a.To), two);
                points.AddRange(new[] { (x1, Top(a.From) + BoxH), (x1, c1), (g, c1), (g, c2), (x2, c2), (x2, Top(a.To) - 2) });
            }
            Arrow(Rounded(points), a.Light);
        }

        foreach (var s in stops)
        {
            double x = X(s.Index), top = Top(s.Index);
            var link = links is not null && s.Index < links.Count ? links[s.Index] : null;
            if (link is not null) sb.Append("<a href=\"").Append(WebUtility.HtmlEncode(link)).Append("\">");
            sb.Append(string.Create(CultureInfo.InvariantCulture, $"<rect x=\"{x:0.#}\" y=\"{top:0.#}\" width=\"{BoxW}\" height=\"{BoxH}\" rx=\"6\" fill=\"#FFFFFF\" stroke=\"#CBD5E1\" stroke-width=\"1.5\"/>"));
            sb.Append(string.Create(CultureInfo.InvariantCulture, $"<text x=\"{x + 14:0.#}\" y=\"{top + 23:0.#}\" font-size=\"12\" font-weight=\"600\" fill=\"{accent}\">{first + s.Index}</text>"));
            var lines = Wrapped(s.Title, s.Outside.Count > 0 ? 1 : 2);
            for (int k = 0; k < lines.Count; k++)
                sb.Append(string.Create(CultureInfo.InvariantCulture, $"<text x=\"{x + 14:0.#}\" y=\"{top + 43 + k * 19:0.#}\" font-size=\"15\" fill=\"#0F172A\">")).Append(WebUtility.HtmlEncode(lines[k])).Append("</text>");
            // What to know that no video here explains.
            if (s.Outside.Count > 0)
                sb.Append(string.Create(CultureInfo.InvariantCulture, $"<text x=\"{x + 14:0.#}\" y=\"{top + 64:0.#}\" font-size=\"12\" fill=\"#64748B\">")).Append(WebUtility.HtmlEncode(Cut("Know first: " + string.Join(", ", s.Outside), 34))).Append("</text>");
            if (link is not null) sb.Append("</a>");
            sb.Append('\n');
        }
        return sb.Append("</svg>\n").ToString();
    }

    /// <summary>Lines with their corners rounded a little.</summary>
    private static string Rounded(List<(double X, double Y)> p)
    {
        var sb = new StringBuilder(string.Create(CultureInfo.InvariantCulture, $"M{p[0].X:0.#} {p[0].Y:0.#}"));
        for (int i = 1; i < p.Count; i++)
        {
            if (i == p.Count - 1) { sb.Append(string.Create(CultureInfo.InvariantCulture, $"L{p[i].X:0.#} {p[i].Y:0.#}")); break; }
            double inX = p[i].X - p[i - 1].X, inY = p[i].Y - p[i - 1].Y, outX = p[i + 1].X - p[i].X, outY = p[i + 1].Y - p[i].Y;
            double inLong = Math.Abs(inX) + Math.Abs(inY), outLong = Math.Abs(outX) + Math.Abs(outY), r = Math.Min(6, Math.Min(inLong, outLong) / 2);
            if (r < 0.5) continue;
            sb.Append(string.Create(CultureInfo.InvariantCulture, $"L{p[i].X - inX / inLong * r:0.#} {p[i].Y - inY / inLong * r:0.#}Q{p[i].X:0.#} {p[i].Y:0.#} {p[i].X + outX / outLong * r:0.#} {p[i].Y + outY / outLong * r:0.#}"));
        }
        return sb.ToString();
    }

    private static string Cut(string text, int most) => text.Length <= most ? text : text[..(most - 1)].TrimEnd(' ', ',') + "…";

    private static List<string> Wrapped(string title, int most)
    {
        const int letters = 27;
        var lines = new List<string> { "" };
        foreach (var word in title.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (lines[^1].Length > 0 && lines[^1].Length + 1 + word.Length > letters)
            {
                if (lines.Count == most) { lines[^1] = Cut(lines[^1] + " " + word + "…", letters); return lines; }
                lines.Add("");
            }
            lines[^1] = lines[^1].Length == 0 ? Cut(word, letters) : lines[^1] + " " + word;
        }
        return lines;
    }

    /// <summary>The map in words, for people who cannot see it.</summary>
    internal static string Words(IReadOnlyList<Stop> stops, int first = 1) =>
        $"A map of {stops.Count} videos. " + string.Join(" ", stops.Where(s => s.After.Count > 0).Select(s => $"Video {first + s.Index} builds on {(s.After.Count == 1 ? "video" : "videos")} {string.Join(" and ", s.After.Select(a => first + a))}."));
}
