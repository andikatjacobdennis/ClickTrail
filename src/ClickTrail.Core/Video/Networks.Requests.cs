using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>Web requests and their answers as cards: method, address, headers and body, and what the status means.</summary>
public sealed partial class NetworkFamily
{
    private const int MostRequests = 6, MostHeaders = 5, MostBody = 9, LongestLine = 46;
    private static readonly string[] Methods = { "GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS" };

    /// <summary>A card's words: its first line, its headers and its body, as they are shown.</summary>
    private sealed record WebCard(IReadOnlyList<(string Name, string Value)> Headers, IReadOnlyList<string> Body, string? Language);

    private static (string Method, string Address) Asked(WebExchange e)
    {
        var parts = e.Request.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 2 && parts[0].All(char.IsLetter) ? (parts[0].ToUpperInvariant(), parts[1]) : ("GET", e.Request.Trim());
    }

    private static List<string> Lines(List<string>? body)
    {
        var lines = (body ?? new()).Select(l => l.TrimEnd().Replace("\t", "  ")).ToList();
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        while (lines.Count > 0 && lines[0].Length == 0) lines.RemoveAt(0);
        return lines;
    }

    /// <summary>The headers with the length of the body filled in when it is asked for with "", and the body.</summary>
    private static WebCard CardOf(Dictionary<string, string>? headers, List<string>? body)
    {
        var lines = Lines(body);
        string length = BodyBytes(lines).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var list = (headers ?? new()).Select(h => (h.Key, Same(h.Key, "Content-Length") && string.IsNullOrWhiteSpace(h.Value) ? length : h.Value)).ToList();
        string type = list.FirstOrDefault(h => Same(h.Key, "Content-Type")).Item2 ?? "";
        string? language = type.Contains("json", StringComparison.OrdinalIgnoreCase) || type.Length == 0 && lines.Count > 0 && lines[0].TrimStart() is ['{' or '[', ..] ? "json" : type.Contains("html", StringComparison.OrdinalIgnoreCase) ? "html" : null;
        return new WebCard(list, lines, language);
    }

    internal static int BodyBytes(IReadOnlyList<string> lines) => Encoding.UTF8.GetByteCount(string.Join("\n", lines));

    private static IEnumerable<string> RequestProblems(Network n)
    {
        if (n.Requests.Count > MostRequests) yield return $"{n.Requests.Count} requests are too many for one scene: use at most {MostRequests}.";
        for (int i = 0; i < n.Requests.Count; i++)
        {
            var e = n.Requests[i];
            string which = $"request {i + 1}: ";
            if (string.IsNullOrWhiteSpace(e.Request)) { yield return which + "\"request\" is its method and address: \"GET /basket/42\"."; continue; }
            var (method, address) = Asked(e);
            if (!Methods.Contains(method)) yield return which + $"\"{method}\" is not a method. Use {string.Join(", ", Methods)}{(UnknownNames.Nearest(method, Methods) is { } near ? $"; did you mean \"{near}\"?" : ".")}";
            if (address.Length > LongestLine) yield return which + $"its address has {address.Length} characters; at most {LongestLine} can be read.";
            foreach (var problem in CardProblems(CardOf(e.Headers, e.Body))) yield return which + problem;
            if (e.Answer is not { } answer) continue;
            var card = CardOf(answer.Headers, answer.Body);
            foreach (var problem in CardProblems(card)) yield return which + "the answer: " + problem;
            if (WebStatus.Of(answer.Status) is not { } status)
                yield return which + $"there is no status {answer.Status}. Known ones near it: {string.Join(", ", WebStatus.Codes.OrderBy(c => Math.Abs(c - answer.Status)).ThenBy(c => c).Take(3).OrderBy(c => c).Select(c => $"{c} ({WebStatus.Of(c)!.Name})"))}.";
            else if (card.Body.Count > 0 && status.Bare) yield return which + $"an answer {answer.Status} ({status.Name}) never has a body: leave its \"body\" out.";
            else if (card.Body.Count > 0 && method == "HEAD") yield return which + "HEAD asks for the headers alone: its answer has no \"body\".";
        }
        int beat = 0;
        var beats = Beats(n);
        for (int k = 0; k < n.Steps.Count; k++)
        {
            string? run = n.Steps[k].Run;
            if (run is not null && !Same(run, "ask") && !Same(run, "answer") && !Same(run, "both") && !All(run)) { yield return $"step {k + 1}: \"run\" is \"ask\" (the next request), \"answer\" (what comes back), \"both\" or \"all\", not \"{run}\"."; yield break; }
            if (n.Steps[k].Run is null && n.Steps[k].Note is not null && beat >= beats.Count) continue;
            if (beat >= beats.Count) { yield return $"step {k + 1}: all requests are done before it. Leave it out, or give it only a \"note\"."; yield break; }
            if (Same(run, "answer") && !beats[beat].Answer) { yield return $"step {k + 1}: request {beats[beat].Request + 1} has not been sent yet; its answer comes after \"run\": \"ask\"."; yield break; }
            if (Same(run, "ask") && beats[beat].Answer) { yield return $"step {k + 1}: request {beats[beat].Request + 1} has no answer yet: \"run\": \"answer\" comes first."; yield break; }
            beat = Next(beats, beat, run);
        }
    }

    private static IEnumerable<string> CardProblems(WebCard card)
    {
        if (card.Headers.Count > MostHeaders) yield return $"{card.Headers.Count} headers are too many to be read: show at most {MostHeaders}.";
        foreach (var (name, value) in card.Headers) if (name.Length + value.Length + 2 > LongestLine) yield return $"the header \"{name}\" is too long to be read: at most {LongestLine} characters with its value.";
        if (card.Body.Count > MostBody) yield return $"a body of {card.Body.Count} lines is too long to be read: show at most {MostBody}.";
        if (card.Body.FirstOrDefault(l => l.Length > LongestLine) is { } line) yield return $"the line \"{line[..24]}…\" of the body is too long to be read: at most {LongestLine} characters.";
        if (card.Headers.FirstOrDefault(h => Same(h.Name, "Content-Length")) is { Value: { } said } && said != BodyBytes(card.Body).ToString(System.Globalization.CultureInfo.InvariantCulture))
            yield return $"\"Content-Length\" says {said}, but the body has {BodyBytes(card.Body)} bytes. Give it \"\" to have it worked out.";
    }

    /// <summary>What happens, one after another: each request sent, and answered when it is.</summary>
    private static IReadOnlyList<(int Request, bool Answer)> Beats(Network n) =>
        n.Requests.SelectMany((e, i) => e.Answer is null ? new[] { (i, false) } : new[] { (i, false), (i, true) }).ToList();

    /// <summary>The first beat after what this step shows.</summary>
    private static int Next(IReadOnlyList<(int Request, bool Answer)> beats, int from, string? run)
    {
        if (from >= beats.Count) return from;
        if (All(run)) return beats.Count;
        if (Same(run, "ask") || Same(run, "answer") || from + 1 >= beats.Count || beats[from + 1].Request != beats[from].Request) return from + 1;
        return from + 2;
    }

    private static string DescribeRequests(Network n) => string.Join(" ", n.Requests.Select(e =>
    {
        var (method, address) = Asked(e);
        return $"The request {method} {address} " + (e.Answer is { } a && WebStatus.Of(a.Status) is { } s ? $"is answered with {s.Code} {s.Name}: {s.Means}." : "gets no answer.");
    }));

    private ScenePlan PlanRequests(Network n, PlanInput input)
    {
        var sheet = Sheet(input);
        bool tall = input.Tall;
        double W = sheet.Width, H = sheet.Height, bottom = H - (Noted(n) ? 98 : 26);
        var beats = Beats(n);
        var steps = n.Steps.Count > 0 ? n.Steps : n.Requests.Select(_ => new NetStep { Run = "both" }).ToList();
        var asks = n.Requests.Select(e => CardOf(e.Headers, e.Body)).ToList();
        var answers = n.Requests.Select(e => e.Answer is { } a ? CardOf(a.Headers, a.Body) : null).ToList();

        // ---------------------------------------------------------------- when everything happens
        const double Goes = 0.9, Comes = 1.0;
        var takes = new double[steps.Count];
        var spans = new (int From, int To)[steps.Count];
        for (int k = 0, b = 0; k < steps.Count; k++)
        {
            int next = steps[k].Run is null && steps[k].Note is not null && b >= beats.Count ? b : Next(beats, b, steps[k].Run);
            spans[k] = (b, next);
            takes[k] = 0.4 + Enumerable.Range(b, next - b).Sum(i => beats[i].Answer ? Comes : Goes + (i > b ? 0.9 : 0)) + Math.Max(0, next - b - 1) * 0.5;
            b = next;
        }
        var at = input.Steps(steps.Select(s => s.At).ToList(), takes, 1, 0.8, 1.0);
        var when = Enumerable.Repeat(double.PositiveInfinity, beats.Count).ToArray();
        for (int k = 0; k < steps.Count; k++)
        {
            double t = at[k];
            for (int i = spans[k].From; i < spans[k].To; i++) { if (i > spans[k].From && !beats[i].Answer) t += 0.9; when[i] = t; t += (beats[i].Answer ? Comes : Goes) + 0.5; }
        }
        double When(int request, bool answer) => beats.Select((b, i) => (b, i)).Where(x => x.b == (request, answer)).Select(x => when[x.i]).DefaultIfEmpty(double.PositiveInfinity).First();

        // ---------------------------------------------------------------- where everything stands
        bool list = n.Requests.Count > 1;
        double side = list && !tall ? 380 : 0, edge = tall ? 20 : 30, between = tall ? 74 : 84;
        double cardWide = tall ? W - 2 * edge : (W - 2 * edge - side - between) / 2;
        double chips = list && tall ? Math.Ceiling(n.Requests.Count / 2.0) * 54 + 14 : 0, areaTop = 20, areaHigh = bottom - areaTop - chips;
        double text = 29, line = text * 1.42;
        double Body(WebCard? c) => c is null || c.Body.Count == 0 ? 0 : 20 + 16 + c.Body.Count * line;
        double Needs(WebCard? c, double head) => head + 14 + (c?.Headers.Count ?? 0) * line + Body(c) + 18;
        const double AskHead = 74, AnswerHead = 118;
        double Longest(WebCard? c) => c is null ? 0 : c.Headers.Select(h => (double)h.Name.Length + h.Value.Length + 2).Concat(c.Body.Select(l => (double)l.Length)).DefaultIfEmpty(0).Max();
        double most = asks.Concat(answers).Max(Longest), room = tall ? areaHigh - between : areaHigh;
        // The letters are as big as the longest line and the highest cards let them; every card is as high as what it says.
        text = Math.Min(text, (cardWide - 60) / Math.Max(1, most * FigureKit.CodeLetter));
        line = text * 1.42;
        double Highest() => Enumerable.Range(0, asks.Count).Max(i => tall ? Needs(asks[i], AskHead) + Needs(answers[i], AnswerHead) : Math.Max(Needs(asks[i], AskHead), Needs(answers[i], AnswerHead)));
        for (int tries = 0; tries < 12 && Highest() > room && text > 18; tries++) { text *= 0.96; line = text * 1.42; }
        double tallest = Math.Max(Highest(), list && !tall ? n.Requests.Count * 68 : 0), askLeft = edge + side, askTop = areaTop + Math.Max(0, (room - tallest) * (tall ? 0.3 : 0.4));
        double answerLeft = tall ? askLeft : askLeft + cardWide + between;
        var sounds = new List<(double, string)>();

        // ---------------------------------------------------------------- one request after another
        double end = at[^1] + takes[^1];
        for (int i = 0; i < n.Requests.Count; i++)
        {
            double sent = When(i, false), back = When(i, true), next = When(i + 1, false);
            if (!double.IsFinite(sent)) break;
            var (method, address) = Asked(n.Requests[i]);
            double askHigh = Math.Max(Needs(asks[i], AskHead), 92), answerHigh = Math.Max(Needs(answers[i], AnswerHead), 134), answerTop = tall ? askTop + askHigh + between : askTop;
            var parts = new List<Figure>();
            Figure Keep(Figure f) { parts.Add(f); return f; }

            var ask = Keep(sheet.Area(askLeft, askTop, cardWide, askHigh, "", "panel", "accent"));
            (ask.Corner, ask.Shadow, ask.Name, ask.Thick) = (14, true, $"request {i + 1}", 3);
            ask.Show(sent, "left", 0.45);
            double badge = Math.Max(92, FigureKit.WidthOf(method, 26) + 36), addressRoom = cardWide - badge - 50;
            var verb = sheet.Area(askLeft + 18, askTop + 16, badge, 44, method, "accent-soft", "accent", "ink", 26).On(ask);
            (verb.Font, verb.Layer, verb.Name, verb.Pad) = ("bold", 1, $"method {i + 1}", 4);
            var where = sheet.Label(askLeft + 18 + badge + 14, askTop + 38, addressRoom, address, Fit(address, 27, addressRoom - 4, true), "ink", "left", "code").On(ask);
            (where.Layer, where.Name) = (1, $"address {i + 1}");
            Fill(sheet, ask, asks[i], askLeft, askTop + AskHead, cardWide, text, line, $"request {i + 1}");
            sounds.Add((sent, "whoosh"));

            // The way there, and the way back.
            double wayX = tall ? W / 2 : askLeft + cardWide + between / 2, wayY = tall ? askTop + askHigh + between / 2 : askTop + 38;
            Figure Arrow(bool there)
            {
                double shift = tall ? there ? -34 : 34 : 0, y = tall ? wayY : wayY + (there ? 0 : 56);
                Figure a, b;
                if (tall) (a, b) = (Point(sheet, wayX + shift, wayY - 26), Point(sheet, wayX + shift, wayY + 26));
                else (a, b) = (Point(sheet, wayX - 32, y), Point(sheet, wayX + 32, y));
                var arrow = sheet.Link(there || tall ? a : b, there || tall ? b : a, "straight", there ? "accent" : "soft", 7);
                (arrow.Gap, arrow.Name) = (0, there ? $"goes {i + 1}" : $"comes {i + 1}");
                return Keep(arrow);
            }
            Arrow(true).Show(sent + 0.45, tall ? "drop" : "left", 0.4);
            if (double.IsFinite(back) && n.Requests[i].Answer is { } answer && WebStatus.Of(answer.Status) is { } status)
            {
                var (colour, icon, _) = status.Look;
                var card = Keep(sheet.Area(answerLeft, answerTop, cardWide, answerHigh, "", "panel", colour));
                (card.Corner, card.Shadow, card.Name, card.Thick) = (14, true, $"answer {i + 1}", 3);
                card.Show(back + 0.25, tall ? "rise" : "right", 0.45);
                var arrow = Arrow(false);
                (arrow.Edge, arrow.Turn) = (colour, 0);
                if (tall) (arrow.Head, arrow.Tail) = ("none", "arrow");
                arrow.Show(back, tall ? "rise" : "right", 0.35);
                var code = sheet.Area(answerLeft + 18, answerTop + 16, 128, 48, answer.Status.ToString(System.Globalization.CultureInfo.InvariantCulture), colour, "none", "on-" + colour, 30).On(card);
                (code.Font, code.Icon, code.IconSize, code.Layer, code.Name, code.Pad) = ("bold", icon, 28, 1, $"status {i + 1}", 6);
                double nameRoom = cardWide - 128 - 50;
                var name = sheet.Label(answerLeft + 18 + 128 + 14, answerTop + 40, nameRoom, status.Name, Fit(status.Name, 28, nameRoom - 8), "ink", "left", "semibold").On(card);
                (name.Layer, name.Name) = (1, $"status name {i + 1}");
                string means = char.ToUpperInvariant(status.Means[0]) + status.Means[1..];
                var meaning = sheet.Label(answerLeft + 20, answerTop + 90, cardWide - 40, means, Fit(means, 25, cardWide - 46), "ink", "left").On(card);
                (meaning.Layer, meaning.Name) = (1, $"meaning {i + 1}");
                Fill(sheet, card, answers[i]!, answerLeft, answerTop + AnswerHead, cardWide, text, line, $"answer {i + 1}");
                sounds.Add((back + 0.2, answer.Status >= 400 ? "hit" : "ding"));
            }
            if (double.IsFinite(next)) foreach (var f in parts) f.Hide(next - 0.32, 0.26);
            if (!list) continue;

            // The list of them all, each with its status when it is known.
            double rowWide = tall ? (W - 2 * edge - 14) / 2 : side - 26, rowHigh = tall ? 46 : 58, rowPitch = tall ? 54 : 68;
            double rowLeft = tall ? edge + i % 2 * (rowWide + 14) : edge, rowTop = tall ? bottom - chips + 14 + i / 2 * rowPitch : askTop + i * rowPitch;
            var row = sheet.Area(rowLeft, rowTop, rowWide, rowHigh, "", "panel", "line").Show(sent + 0.1, "fade", 0.3);
            (row.Corner, row.Name) = (10, $"row {i + 1}");
            row.Paint(sent + 0.1, edge: "accent", thick: 3.5, seconds: 0.2);
            if (double.IsFinite(next)) row.Paint(next - 0.1, edge: "line", thick: 2, seconds: 0.2);
            string shortly = $"{method} {address}";
            double wordsWide = rowWide - 118;
            if (FigureKit.WidthOf(shortly, 19, true) > wordsWide) shortly = shortly[..Math.Max(4, (int)(wordsWide / FigureKit.WidthOf("x", 19, true)) - 1)] + "…";
            var words = sheet.Label(rowLeft + 14, rowTop + rowHigh / 2, wordsWide, shortly, Fit(shortly, 21, wordsWide - 2, true), "ink", "left", "code").On(row);
            (words.Layer, words.Name) = (1, $"asked {i + 1}");
            if (double.IsFinite(back) && n.Requests[i].Answer is { } a2 && WebStatus.Of(a2.Status) is { } s2)
            {
                var mark = sheet.Box(rowLeft + rowWide - 52, rowTop + rowHigh / 2, 88, 34, s2.Code.ToString(System.Globalization.CultureInfo.InvariantCulture), s2.Look.Colour, "none", "on-" + s2.Look.Colour, 22).On(row);
                (mark.Shape, mark.Font, mark.Icon, mark.IconSize, mark.Layer, mark.Pad, mark.Name) = ("pill", "semibold", s2.Look.Icon, 20, 1, 6, $"mark {i + 1}");
                mark.Show(back + 0.5, "pop", 0.3);
            }
        }
        Notes(sheet, n, at);
        return new FigurePlan(sheet) { Steps = at, End = Math.Max(end, sheet.Last) + 0.4, Sounds = sounds.OrderBy(s => s.Item1).ToList() };
    }

    /// <summary>The headers of a card, and its body on a ground of its own.</summary>
    private static void Fill(FigureSheet sheet, Figure card, WebCard words, double left, double top, double w, double size, double line, string name)
    {
        double y = top + 14;
        for (int r = 0; r < words.Headers.Count; r++)
        {
            var (key, value) = words.Headers[r];
            double keyWide = FigureKit.WidthOf(key + ": ", size, true);
            var a = sheet.Label(left + 22, y + line / 2, keyWide + 6, key + ":", size, "soft", "left", "code").On(card);
            var b = sheet.Label(left + 22 + keyWide, y + line / 2, w - 40 - keyWide, value, size, "ink", "left", "code").On(card);
            (a.Layer, b.Layer, b.Name) = (1, 1, $"header {name} {key}");
            y += line;
        }
        if (words.Body.Count == 0) return;
        y += words.Headers.Count > 0 ? 14 : 4;
        double high = words.Body.Count * line + 16;
        var ground = sheet.Area(left + 14, y, w - 28, high, "", "window", "line").On(card);
        (ground.Corner, ground.Layer, ground.Name) = (8, 1, $"body {name}");
        for (int r = 0; r < words.Body.Count; r++)
        {
            var code = sheet.Code(left + 28, y + 8 + (r + 0.5) * line, w - 50, words.Body[r], words.Language, size).On(card);
            (code.Layer, code.Ink, code.Name) = (2, "#E2E8F0", $"body {name} line {r + 1}");
        }
    }
}
