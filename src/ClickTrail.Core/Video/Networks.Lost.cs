using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>Packets that get lost: the sender waits, hears nothing, and sends them again.</summary>
public sealed partial class NetworkFamily
{
    private const int MostPackets = 8, MostWindow = 4;

    private static IEnumerable<string> LostProblems(Network n)
    {
        var l = n.Lost!;
        var (delay, problem) = NetworkRoutes.Between(n, l.From, l.To, l.Delay);
        if (problem is not null) yield return "\"lost\": " + problem;
        if (l.Packets is < 1 or > MostPackets) yield return $"\"packets\" is from 1 to {MostPackets}.";
        if (l.Window is < 1 or > MostWindow) yield return $"\"window\", how many packets may be unanswered, is from 1 to {MostWindow}.";
        if (l.Gap <= 0) yield return "\"gap\" is the time between two packets sent one after the other, in milliseconds: more than 0.";
        if (l.Lose.Count > 5) yield return "more than 5 losses are too many to be followed.";
        foreach (var text in l.Lose)
            if (NetworkLoss.Read(text) is not { } what) yield return $"\"lose\" names packets by number, [2], or their answers, [\"answer 2\"]; \"{text}\" is neither.";
            else if (what.Number < 1 || what.Number > l.Packets) yield return $"\"lose\": there is no packet {what.Number}; they go from 1 to {l.Packets}.";
        if (delay is { } d && l.Timeout is { } timeout && timeout <= 2 * d) yield return $"\"timeout\" has to be longer than a round trip, {Ms(2 * d, NumberStyle.Plain)}, or everything is sent twice.";
        foreach (var wrong in Reaches(n.Steps, Enumerable.Range(1, Math.Clamp(l.Packets, 1, MostPackets)).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToList(), -1).Problems) yield return wrong;
    }

    private static (LostRun Run, LostRun Without, double Delay, double Timeout)? LostStory(Network n)
    {
        var l = n.Lost!;
        if (NetworkRoutes.Between(n, l.From, l.To, l.Delay).Delay is not { } delay) return null;
        double timeout = l.Timeout ?? 4 * delay;
        LostRun Run(IEnumerable<(int, bool)> lose) => NetworkLoss.Follow(l.Packets, delay, timeout, l.Window, l.Gap, lose);
        return (Run(l.Lose.Select(NetworkLoss.Read).Where(x => x is not null).Select(x => x!.Value)), Run(Array.Empty<(int, bool)>()), delay, timeout);
    }

    private static string? DescribeLost(Network n)
    {
        if (LostStory(n) is not var (run, without, _, timeout)) return null;
        var lost = run.Packets.Where(p => p.Lost).Select(p => p.Answer ? $"the answer to packet {p.Number}" : $"packet {p.Number}").ToList();
        return $"{(n.Lost!.Packets == 1 ? "One packet is" : $"{n.Lost.Packets} packets are")} sent, each answered when it is there. "
            + (lost.Count == 0 ? $"All of it takes {Ms(run.Total, NumberStyle.Plain)}." : $"{char.ToUpperInvariant(Listed(lost)[0])}{Listed(lost)[1..]} {(lost.Count == 1 ? "is" : "are")} lost. When no answer has come for {Ms(timeout, NumberStyle.Plain)}, the packet is sent again. All of it takes {Ms(run.Total, NumberStyle.Plain)}, and {Ms(without.Total, NumberStyle.Plain)} when nothing is lost.");
    }

    private ScenePlan PlanLost(Network n, PlanInput input)
    {
        var l = n.Lost!;
        var sheet = Sheet(input);
        if (LostStory(n) is not var (run, without, delay, timeout)) return new FigurePlan(sheet);
        bool tall = input.Tall;
        var numbers = input.Numbers;
        double W = sheet.Width, H = sheet.Height, foot = tall ? 150 : 0, top = 112, bottom = H - (Noted(n) ? 104 : 34) - foot;
        double x1 = tall ? 290 : 400, x2 = tall ? W - 100 : W - 520, unit = (bottom - top) / run.Total;
        double Y(double ms) => top + ms * unit;
        Sides(sheet, l.From ?? "Laptop", l.To ?? "Server", x1, x2, top - 4, bottom + 4);

        // ---------------------------------------------------------------- when everything happens
        var steps = n.Steps.Count > 0 ? n.Steps : RunAll;
        var order = Enumerable.Range(1, l.Packets).ToList();
        var until = Reaches(steps, order.Select(i => i.ToString(CultureInfo.InvariantCulture)).ToList(), -1).Until;
        // Until a packet and all before it are answered.
        double Done(int k) => k < 0 ? 0 : run.Answered.Where(a => a.Number <= k + 1).Max(a => a.At);
        double rate = Math.Clamp(2.5 + 0.55 * run.Packets.Count, 4, 13) / run.Total;
        var takes = steps.Select((_, k) => 0.3 + (Done(until[k]) - Done(k == 0 ? -1 : until[k - 1])) * rate).ToArray();
        var at = input.Steps(steps.Select(s => s.At).ToList(), takes, 1, 1.0, 1.0);
        var known = new List<(double T, double Ms)> { (0, 0) };
        for (int k = 0; k < steps.Count; k++)
        {
            double from = Done(k == 0 ? -1 : until[k - 1]), to = Done(until[k]);
            if (to > from) { known.Add((at[k], from)); known.Add((at[k] + (to - from) * rate, to)); }
        }
        double reached = known[^1].Ms;
        // When a moment of the story is seen: in the stretch that holds it.
        double T(double ms)
        {
            for (int i = 1; i < known.Count; i++) if (ms <= known[i].Ms + 1e-9 && known[i].Ms > known[i - 1].Ms) return known[i - 1].T + (Math.Max(ms, known[i - 1].Ms) - known[i - 1].Ms) * rate;
            return known[^1].T;
        }
        var sounds = new List<(double, string)>();

        // ---------------------------------------------------------------- the packets, their answers, and the waits
        foreach (var p in run.Packets)
        {
            if (p.Leaves > reached - 1e-9) continue;
            double go = T(p.Leaves), seconds = Math.Max(0.15, delay * rate), from = p.Answer ? x2 : x1, to = p.Answer ? x1 : x2;
            string text = p.Answer ? $"got {p.Number}" + (p.Again ? " before" : "") : p.Again ? $"{p.Number} again" : numbers.Write(p.Number, 0);
            double share = l.Window == 1 ? 0.24 : 0.12 + 0.15 * ((p.Number - 1) % l.Window), size = p.Answer ? 23 : 25;
            var (arrow, words) = Rung(sheet, from, Y(p.Leaves), to, Y(p.Arrives), text, p.Lost ? "bad" : p.Answer ? "good" : "accent", size, share, go, seconds, "back", p.Lost);
            (words.Font, words.Name, arrow.Name) = (p.Answer ? "regular" : "semibold", text, (p.Answer ? "answer " : "packet ") + $"{p.Number}.{p.Try}");
            sounds.Add((go, p.Lost ? "whoosh" : "tick"));
            if (!p.Lost) continue;
            double cx = from + (to - from) * 0.58, cy = Y(p.Leaves) + (Y(p.Arrives) - Y(p.Leaves)) * 0.58, bang = go + seconds * 0.55;
            var cross = sheet.Icon(cx, cy, 36, "cross", "bad").Show(bang, "pop", 0.3);
            (cross.Name, cross.Layer) = ("lost", 3);
            var word = sheet.Label(cx + (p.Answer ? -26 : 26), cy, 60, "lost", 22, "ink", p.Answer ? "right" : "left", "semibold").Show(bang, "fade", 0.2);
            (word.Name, word.Layer) = ("lost word", 3);
            sounds.Add((bang, "hit"));
        }
        double lastWords = double.NegativeInfinity;
        for (int i = 0; i < run.Timers.Count; i++)
        {
            var timer = run.Timers[i];
            if (timer.Until > reached - 1e-9) continue;
            double x = x1 - 24 - i % 3 * 16, y1 = Y(timer.From), y2 = Y(timer.Until), go = T(timer.From), seconds = T(timer.Until) - go;
            var wait = sheet.Line(x, y1, x, y2, "warn", 5).Show(go, "draw", seconds);
            (wait.Dashed, wait.Name) = (true, $"wait {timer.Number}");
            double wy = Math.Max(y2 - 30, lastWords + 66), wide = x1 - 24 - 32 - 40;
            lastWords = wy;
            string says = $"{timer.Number}: no answer\nin {Ms(timeout, numbers)}";
            var words = sheet.Label(x1 - 24 - 2 * 16 - 14, wy, wide, says, tall ? 23 : 25, "ink", "right", "regular", 2).Show(T(timer.Until) - 0.2, "fade", 0.3);
            words.Name = $"no answer {timer.Number}";
        }

        // ---------------------------------------------------------------- what it came to
        double end = at[^1] + takes[^1];
        double cx1 = tall ? 40 : 1190, cy1 = tall ? bottom + 52 : 190;
        sheet.Icon(cx1, cy1, 34, "clock", "soft");
        var clock = sheet.Label(cx1 + 28, cy1, 230, "", 34, "ink", "left", "bold");
        (clock.Name, clock.Words) = ("clock", Counts(known, numbers));
        var facts = new List<(string What, string Value, string Name)>
        {
            ("Packets sent", numbers.Write(run.Sent, 0), "sent"), ("Lost on the way", numbers.Write(run.Lost, 0), "lost count"), ("Without a loss", Ms(without.Total, numbers), "without"),
        };
        if (until[^1] == l.Packets - 1)
            for (int i = 0; i < facts.Count; i++)
            {
                double fx = tall ? 330 : 1172, fy = tall ? bottom + 40 + i * 38 : 270 + i * 50, fw = tall ? W - 330 - 24 : W - 1172 - 30;
                sheet.Label(fx, fy, fw - 130, facts[i].What, 24, "soft", "left").Show(end + 0.2 * i, "fade", 0.3);
                sheet.Label(fx + fw, fy, 150, facts[i].Value, 26, "ink", "right", "semibold").Show(end + 0.2 * i, "fade", 0.3).Name = facts[i].Name;
            }
        Notes(sheet, n, at);
        return new FigurePlan(sheet) { Steps = at, End = Math.Max(end + 0.6, sheet.Last) + 0.4, Sounds = sounds.OrderBy(s => s.Item1).ToList() };
    }
}
