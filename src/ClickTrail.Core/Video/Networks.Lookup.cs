namespace ClickTrail.Core.Video;

/// <summary>A name looked up: who asks whom, step by step, and what is kept for next time.</summary>
public sealed partial class NetworkFamily
{
    private const int MostAsks = 4;

    private static IEnumerable<string> LookupProblems(Network n)
    {
        var l = n.Lookup!;
        if (!NetworkLookup.IsName(l.Name)) yield return $"\"lookup\" needs a \"name\" of at least two parts: \"www.shop.example\"{(l.Name.Length > 0 ? $", not \"{l.Name}\"" : "")}.";
        if (!NetworkRoutes.IsAddress(l.Address)) yield return "\"lookup\" needs the \"address\" the name has, four numbers from 0 to 255: \"203.0.113.5\".";
        if (l.Keep is < 0 or > 604800) yield return "\"keep\" is for how many seconds the answer may be kept, from 0 to 604800 (a week).";
        if (new[] { l.Delays.Near, l.Delays.Root, l.Delays.Ending, l.Delays.Own }.Any(d => d <= 0)) yield return "\"delays\" are milliseconds one way, each more than 0.";
        if (l.Asks.Count > MostAsks) yield return $"{l.Asks.Count} questions are too many for one scene: use at most {MostAsks}.";
        double before = 0;
        for (int i = 0; i < l.Asks.Count; i++)
        {
            var ask = l.Asks[i];
            if (string.IsNullOrWhiteSpace(ask.By)) yield return $"question {i + 1} needs \"by\": who asks.";
            if (ask.After < before) yield return $"question {i + 1}: \"after\" is counted from the first question, so it cannot be less than {before.ToString(System.Globalization.CultureInfo.InvariantCulture)}.";
            before = Math.Max(before, ask.After);
            if (ask.Name is { } other && !Same(other, l.Name))
            {
                if (!NetworkLookup.IsName(other)) yield return $"question {i + 1}: \"{other}\" is not a name of at least two parts.";
                if (ask.Address is null || !NetworkRoutes.IsAddress(ask.Address)) yield return $"question {i + 1}: another name needs its \"address\" too.";
            }
        }
        if (NetworkLookup.IsName(l.Name) && l.Asks.All(a => a.Name is null || NetworkLookup.IsName(a.Name)) && l.Asks.All(a => !string.IsNullOrWhiteSpace(a.By)) && NetworkLookup.Follow(l).Columns.Count > 6)
            yield return "too many take part to be read: use fewer askers, or names with the same ending.";
        foreach (var problem in Reaches(n.Steps, Questions(l), -1).Problems) yield return problem;
    }

    /// <summary>What "run" can go on to: the questions, by their number.</summary>
    private static List<string> Questions(NetLookup l) => Enumerable.Range(1, NetworkLookup.Asks(l).Count).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();

    private static string Later(double seconds) => seconds switch
    {
        0 => "", 1 => "1 second later", < 120 => $"{seconds:0.##} seconds later", < 7200 => $"{seconds / 60:0.#} minutes later", < 172800 => $"{seconds / 3600:0.#} hours later", _ => $"{seconds / 86400:0.#} days later",
    };

    /// <summary>"240 s left", "2 days left".</summary>
    private static string Left(double seconds) => (seconds switch { < 1000 => $"{seconds:0} s", < 7200 => $"{seconds / 60:0} min", < 129600 => $"{seconds / 3600:0} hours", _ => $"{seconds / 86400:0} days" }) + " left";

    private static string DescribeLookup(Network n)
    {
        var story = NetworkLookup.Follow(n.Lookup!);
        return string.Join(" ", story.Runs.Select((r, i) => $"{(i == 0 ? "" : Later(r.After) is { Length: > 0 } later ? char.ToUpperInvariant(later[0]) + later[1..] + ", " : "Then ")}{r.By} looks up {r.Name}: "
            + (r.Hops.Count == 0 ? "it still has the answer in its own memory." : r.KnownBy == LookupStory.Resolver ? $"its provider's name server still knows it; {Ms(r.Ms, NumberStyle.Plain)}." : $"{Listed(Asked(r))} {(Asked(r).Count > 1 ? "are" : "is")} asked for it; {Ms(r.Ms, NumberStyle.Plain)}.")));

        // The servers the provider's name server had to ask.
        List<string> Asked(LookupRun r) => r.Hops.Where(h => h.Text.EndsWith('?') && story.Columns[h.To] != LookupStory.Resolver).Select(h => "the " + char.ToLowerInvariant(story.Columns[h.To][0]) + story.Columns[h.To][1..]).ToList();
    }

    private ScenePlan PlanLookup(Network n, PlanInput input)
    {
        var l = n.Lookup!;
        var sheet = Sheet(input, NetworkLookup.Follow(l).Columns.Count > 5);
        bool tall = input.Tall;
        var numbers = input.Numbers;
        double W = sheet.Width, H = sheet.Height, bottom = H - (Noted(n) ? 98 : 20);
        var story = NetworkLookup.Follow(l);
        var runs = story.Runs;
        var steps = n.Steps.Count > 0 ? n.Steps : Questions(l).Select(q => new NetStep { Run = q }).ToList();
        var until = Reaches(steps, Questions(l), -1).Until;
        int most = Math.Max(4, runs.Max(r => r.Hops.Count));

        // ---------------------------------------------------------------- those who take part
        var keepers = runs.Select(r => r.By).Distinct().Append(LookupStory.Resolver).ToList();
        int Rows(string who) => Math.Max(1, runs.SelectMany(r => r.Then).Where(k => k.By == who).Select(k => k.Name).Distinct().Count());
        double row = tall ? 55 : 56, head = 40, between = tall ? 14 : 22, pitch = tall ? 34 : 38;
        double Box(string who) => head + Rows(who) * row + 8;
        double under = tall ? Math.Max(keepers.SkipLast(1).Sum(k => Box(k) + between), Box(keepers[^1]) + between + runs.Count * pitch) : 0;
        double wide = tall ? W - 16 : 1070, each = wide / story.Columns.Count, left = tall ? 8 : 16, headHigh = 112, ladderBottom = tall ? Math.Min(bottom - 56 - under, 760) : bottom - 54, rowsTop = headHigh + 34;
        double X(int c) => left + (c + 0.5) * each;
        for (int c = 0; c < story.Columns.Count; c++)
        {
            string name = story.Columns[c];
            bool asks = runs.Any(r => r.By == name);
            var card = sheet.Area(X(c) - each / 2 + 5, 12, each - 10, headHigh - 12, "", "panel", "line");
            (card.Corner, card.Name, card.Shadow) = (12, "place " + name, true);
            var look = asks ? NetworkRoutes.LookOf(new NetPlace { Name = name }, false) : NetworkRoutes.Looks.First(k => k.Id == "server");
            Picture(sheet, look, X(c), 36, 34).On(card).Layer = 1;
            bool two = FigureKit.WidthOf(name, 21) > each - 24;
            var label = sheet.Label(X(c), two ? 82 : 76, each - 16, name, two ? Math.Min(21, Fit(name.Split(' ').OrderByDescending(p => p.Length).First() + " ", 21, each - 18)) : 21, "ink", "center", "semibold", two ? 2 : 1).On(card);
            (label.Layer, label.Name) = (1, "name " + name);
            var line = sheet.Line(X(c), headHigh + 2, X(c), ladderBottom, "line", 3);
            line.Layer = -2;
        }

        // ---------------------------------------------------------------- when everything happens
        double Hop = 1.05;
        double Takes(int i) => runs[i].Hops.Count == 0 ? 2.0 : runs[i].Hops.Count * Hop + 0.9;
        var takes = steps.Select((_, k) => 0.2 + Enumerable.Range((k == 0 ? -1 : until[k - 1]) + 1, until[k] - (k == 0 ? -1 : until[k - 1])).Sum(i => Takes(i) + 0.3)).ToArray();
        var at = input.Steps(steps.Select(s => s.At).ToList(), takes, 1, 1.0, 1.0);
        var starts = Enumerable.Repeat(double.PositiveInfinity, runs.Count + 1).ToArray();
        for (int k = 0; k < steps.Count; k++)
        {
            double t = at[k];
            for (int i = (k == 0 ? -1 : until[k - 1]) + 1; i <= until[k]; i++) { starts[i] = t; t += Takes(i) + 0.3; }
        }
        var sounds = new List<(double, string)>();

        // ---------------------------------------------------------------- the questions and their answers
        double rowHigh = Math.Min(74, (ladderBottom - rowsTop) / most), end = 1;
        var caption = sheet.Label(tall ? 20 : left + 6, ladderBottom + 27, wide - 20, "", 25, "ink", "left", "semibold");
        caption.Name = "caption";
        for (int i = 0; i < runs.Count && double.IsFinite(starts[i]); i++)
        {
            var run = runs[i];
            double t = starts[i], gone = starts[i + 1];
            string who = (i > 0 && run.After > runs[0].After ? numbers.Restyled(Later(run.After)) + ": " : "") + run.By;
            caption.Say(t, $"{who} looks up {run.Name}");
            for (int h = 0; h < run.Hops.Count; h++)
            {
                var hop = run.Hops[h];
                double go = t + 0.3 + h * Hop, y = rowsTop + (h + 0.78) * rowHigh, x1 = X(hop.From), x2 = X(hop.To), room = Math.Abs(x2 - x1) - 18;
                bool question = hop.Text.EndsWith('?');
                var arrow = sheet.Link(Point(sheet, x1, y), Point(sheet, x2, y), "straight", question ? "accent" : "good", 4).Show(go, "draw", 0.5);
                (arrow.Gap, arrow.Name) = (3, $"hop {i + 1}.{h + 1}");
                double size = Fit(hop.Text, tall ? 21 : 23, room - 4);
                bool two = size < 18.5;
                if (two) size = Math.Min(Math.Min(tall ? 20 : 22, (rowHigh - 12) / 2.8), Fit(LongestHalf(hop.Text), tall ? 20 : 22, room - 6));
                double high = size * 1.4 * (two ? 2 : 1);
                var words = sheet.Label((x1 + x2) / 2, y - high / 2 - 5, room, two ? Halved(hop.Text) : hop.Text, size, "ink", "center", "regular", two ? 2 : 1).Show(go + 0.1, "fade", 0.25);
                (words.Layer, words.Name) = (2, $"says {i + 1}.{h + 1}");
                if (double.IsFinite(gone)) { arrow.Hide(gone - 0.15, 0.2); words.Hide(gone - 0.15, 0.2); }
                sounds.Add((go, question ? "whoosh" : "tick"));
            }
            double done = t + Takes(i);
            if (run.Hops.Count == 0)
            {
                // Nobody is asked: the answer is still there.
                string mine = "I still have it: " + run.Then.First(k => k.By == run.By && k.Name == run.Name).Value;
                double boxWide = FigureKit.WidthOf(mine, 23) + 76, at0 = X(story.Columns.ToList().FindIndex(c => c == run.By)), boxX = Math.Max(at0, left + boxWide / 2 + 4);
                var still = sheet.Box(boxX, rowsTop + 40, boxWide, 50, mine, "good", "none", "on-good", 23).Show(t + 0.4, "pop", 0.35);
                (still.Shape, still.Icon, still.IconSize, still.Name, still.Layer, still.Font) = ("pill", "tick", 24, $"still {i + 1}", 3, "semibold");
                if (double.IsFinite(gone)) still.Hide(gone - 0.15, 0.2);
                sounds.Add((t + 0.4, "ding"));
            }
            caption.Say(done - 0.4, run.Hops.Count == 0 ? $"{who} still has it: no question is needed" : $"{who} has the address after {Ms(run.Ms, numbers)}");
            end = done;
        }

        // ---------------------------------------------------------------- what is kept, and how long each question took
        double px = tall ? 12 : 1106, panelWide = tall ? (W - 36) / 2 : W - 1106 - 16;
        var place = new Dictionary<string, (double X, double Y)>();
        double py = tall ? ladderBottom + 56 : 12;
        foreach (var who in keepers)
        {
            bool second = tall && who == LookupStory.Resolver;
            place[who] = (second ? px + panelWide + 12 : px, second ? ladderBottom + 56 : py);
            if (!second) py += Box(who) + between;
        }
        // On an upright picture the list of questions stands under what the name server keeps.
        double listX = tall ? px + panelWide + 12 : px, listY = tall ? ladderBottom + 56 + Box(LookupStory.Resolver) + between : py + 4;
        foreach (var who in keepers)
        {
            var (x, y) = place[who];
            var box = sheet.Area(x, y, panelWide, Box(who), "", "panel", "line");
            (box.Corner, box.Layer, box.Name) = (12, -1, "memory " + who);
            string title = (who == LookupStory.Resolver ? "The name server" : who) + " keeps";
            sheet.Label(x + 16, y + 24, panelWide - 30, title, Fit(title, 24, panelWide - 34), "ink", "left", "semibold").Name = "keeps " + who;
            var names = runs.SelectMany(r => r.Then).Where(k => k.By == who).Select(k => k.Name).Distinct().ToList();
            for (int r = 0; r < names.Count; r++)
            {
                double ry = y + head + (r + 0.5) * row, inner = panelWide - 28;
                var ground = sheet.Area(x + 8, ry - row / 2 + 2, panelWide - 16, row - 5, "", "head", "line");
                (ground.Corner, ground.Layer, ground.Name, ground.Opacity) = (8, 0, $"kept {who} {names[r]}", 0);
                var name = sheet.Label(x + 18, ry - 12, inner, names[r], Fit(names[r], 21, inner, true), "ink", "left", "code").On(ground);
                name.Layer = 1;
                var says = sheet.Label(x + 18, ry + 12, inner, "", 20, "soft", "left").On(ground);
                (says.Layer, says.Name) = (1, $"left {who} {names[r]}");
                bool there = false;
                for (int i = 0; i < runs.Count && double.IsFinite(starts[i]); i++)
                {
                    LookupKept? Find(IReadOnlyList<LookupKept> list) => list.FirstOrDefault(k => k.By == who && k.Name == names[r]);
                    string Says(LookupKept k) => $"{k.Value}, {Left(k.Until - runs[i].After)}";
                    // Time has gone by since the last question: less is left, or it is too old.
                    var before = Find(runs[i].Before);
                    if (there && before is null) { says.Say(starts[i], "too old: thrown away"); ground.Fade(starts[i] + 0.9, 0, 0.3); there = false; }
                    else if (there && before is not null)
                    {
                        says.Say(starts[i], Says(before));
                        bool used = who == runs[i].By && names[r] == runs[i].Name || who == LookupStory.Resolver && runs[i].Hops.Count > 0 && Used(runs[i], names[r]);
                        if (used) ground.Paint(starts[i] + 0.4, edge: "good", thick: 4).Paint(starts[i] + Takes(i), edge: "line", thick: 2);
                    }
                    if (Find(runs[i].Then) is { } then && (before is null || then.Until > before.Until + 1e-9))
                    {
                        // Learned from an answer: when that one has come.
                        int hop = Enumerable.Range(0, runs[i].Hops.Count).LastOrDefault(h => who == LookupStory.Resolver ? story.Columns[runs[i].Hops[h].To] == who && Tells(runs[i].Hops[h], names[r], then) : h == runs[i].Hops.Count - 1, runs[i].Hops.Count - 1);
                        double learned = starts[i] + 0.3 + hop * Hop + 0.6;
                        says.Say(learned, Says(then), 0.1);
                        ground.Fade(learned, 1, 0.3).Pulse(learned, 1.04);
                        ground.Paint(learned, edge: "accent", thick: 3.5).Paint(learned + 1.2, edge: "line", thick: 2);
                        there = true;
                    }
                }
            }
        }
        for (int i = 0; i < runs.Count && double.IsFinite(starts[i]); i++)
        {
            string who = $"{i + 1}. {runs[i].By}" + (runs[i].After > 0 ? $", after {Left(runs[i].After)[..^5]}" : ""), took = Ms(runs[i].Ms, numbers);
            double y = listY + 18 + i * pitch;
            sheet.Label(listX + 8, y, panelWide - 110, who, Fit(who, 24, panelWide - 116), "ink", "left").Show(starts[i], "fade", 0.3).Name = $"question {i + 1}";
            sheet.Label(listX + panelWide - 8, y, 110, took, 24, "ink", "right", "bold").Show(starts[i] + Takes(i) - 0.4, "pop", 0.3).Name = $"took {i + 1}";
        }
        Notes(sheet, n, at);
        return new FigurePlan(sheet) { Steps = at, End = Math.Max(end, sheet.Last) + 0.4, Sounds = sounds.OrderBy(s => s.Item1).ToList() };

        // The memory that saved a question: the name itself, or the last server that was still known.
        bool Used(LookupRun run, string name) => run.KnownBy == LookupStory.Resolver ? name == run.Name
            : name == NetworkLookup.Domain(run.Name) && run.Before.Any(k => k.By == LookupStory.Resolver && k.Name == name) || name == NetworkLookup.Ending(run.Name) && !run.Before.Any(k => k.By == LookupStory.Resolver && k.Name == NetworkLookup.Domain(run.Name));
        static bool Tells(LookupHop hop, string name, LookupKept kept) => hop.Text.StartsWith("ask the server", StringComparison.Ordinal) ? hop.Text.EndsWith(" " + name, StringComparison.Ordinal) : hop.Text.StartsWith(kept.Value, StringComparison.Ordinal);
    }

    /// <summary>A text broken at the space nearest its middle, or at a dot when it has no space.</summary>
    private static string Halved(string text)
    {
        var cuts = Enumerable.Range(1, Math.Max(0, text.Length - 2)).Where(i => text[i] == ' ').ToList();
        bool dots = cuts.Count == 0;
        if (dots) cuts = Enumerable.Range(1, Math.Max(0, text.Length - 2)).Where(i => text[i] == '.').ToList();
        if (cuts.Count == 0) return text;
        int cut = cuts.OrderBy(i => Math.Abs(i - text.Length / 2.0)).First();
        return text[..(dots ? cut + 1 : cut)] + "\n" + text[(cut + 1)..];
    }

    private static string LongestHalf(string text) => Halved(text).Split('\n').OrderByDescending(p => p.Length).First();
}
