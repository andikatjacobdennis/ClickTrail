namespace ClickTrail.Core.Video;

/// <summary>Releases on their way: a lane for each environment, gates that wait for a yes, and the way back when one goes wrong.</summary>
public sealed partial class PipelineFamily
{
    internal enum MoveKind { Still, Enters, Waits, Opens, Fails, Back }

    /// <summary>What a step does to the environments.</summary>
    /// <param name="Version">The release it is about: the one that comes in, waits, fails or comes back.</param>
    /// <param name="Old">The release that ran there until then.</param>
    internal sealed record LaneMove(MoveKind Kind, int Place = -1, string Version = "", string? Old = null, string? Text = null);

    /// <summary>What runs in each environment after every step, worked out from the rules: in order, not past a closed gate, back only to what ran there.</summary>
    internal static (IReadOnlyList<LaneMove> Moves, IReadOnlyList<string?> Running, IReadOnlyList<string> Problems) Follow(Pipeline p)
    {
        int n = p.Environments.Count;
        var problems = new List<string>();
        var moves = new List<LaneMove>();
        var now = p.Environments.Select(e => string.IsNullOrWhiteSpace(e.Version) ? null : e.Version.Trim()).ToArray();
        var past = Enumerable.Range(0, n).Select(_ => new List<string>()).ToArray();
        var been = now.Select(v => v is null ? new HashSet<string>() : new HashSet<string> { v }).ToArray();
        var waits = new string?[n];
        var trouble = new bool[n];
        string? last = null;
        int at = -1, broken = -1;
        string names = Quoted(p.Environments.Select(e => e.Name));
        int Place(string? name) => p.Environments.FindIndex(e => Same(e.Name, name));
        void Enter(int place, string version, MoveKind kind)
        {
            moves.Add(new LaneMove(kind, place, version, now[place]));
            if (now[place] is { } old) past[place].Add(old);
            (now[place], waits[place], trouble[place], at, last) = (version, null, false, place, version);
            been[place].Add(version);
        }
        for (int k = 0; k < p.Steps.Count; k++)
        {
            var step = p.Steps[k];
            string which = $"step {k + 1}";
            int before = moves.Count;
            int things = new[] { step.Release ?? step.To, step.Approve, step.Fail, step.Back }.Count(x => x is not null);
            if (step.Run is not null || step.Fix is not null) problems.Add($"{which}: \"run\" and \"fix\" go with \"stages\"; environments have \"release\", \"approve\", \"fail\" and \"back\".");
            else if (things > 1 || things == 0 && step.Note is null) problems.Add($"{which} does one thing: \"release\", \"approve\", \"fail\" or \"back\" (with a \"note\" if you like).");
            else if (step.On is not null && step.Fail is null && step.Back is null) problems.Add($"{which}: \"on\" goes with \"fail\" and \"back\"; a release has \"to\".");
            if (step.On is { } named && Place(named) < 0) problems.Add($"{which}: \"on\": \"{named}\" is not an environment ({names}).");
            else if (step.Release is not null || step.To is not null)
            {
                string? version = step.Release?.Trim() ?? last;
                int to = step.To is { } goal ? Place(goal) : version is null ? -1 : Enumerable.Range(0, n).FirstOrDefault(i => !been[i].Contains(version) && waits[i] != version, -1);
                if (string.IsNullOrEmpty(version)) problems.Add($"{which} needs the release's number: \"release\": \"2.1\".");
                else if (to < 0) problems.Add(step.To is { } odd ? $"{which}: \"to\": \"{odd}\" is not an environment ({names})." : $"{which}: {version} has already been to every environment.");
                else if (now[to] == version) problems.Add($"{which}: {version} already runs on \"{p.Environments[to].Name}\".");
                else if (waits[to] is { } first) problems.Add($"{which}: {(first == version ? version + " already" : first + " still")} waits at the gate of \"{p.Environments[to].Name}\": {{ \"approve\": \"{p.Environments[to].Name}\" }} opens it.");
                else if (to > 0 && !been[to - 1].Contains(version)) problems.Add($"{which} puts {version} on \"{p.Environments[to].Name}\" before it has been on \"{p.Environments[to - 1].Name}\": a release goes through them in order.");
                else if (to > 0 && trouble[to - 1] && now[to - 1] == version) problems.Add($"{which} sends {version} on, though it fails on \"{p.Environments[to - 1].Name}\".");
                else if (Who(p.Environments[to].Approval) is not null)
                {
                    waits[to] = version;
                    (last, at) = (version, to);
                    moves.Add(new LaneMove(MoveKind.Waits, to, version, now[to]));
                }
                else Enter(to, version, MoveKind.Enters);
            }
            else if (step.Approve is { } gate)
            {
                int to = Place(gate);
                if (to < 0) problems.Add($"{which} approves \"{gate}\", which is not an environment ({names}).");
                else if (Who(p.Environments[to].Approval) is null) problems.Add($"{which} approves \"{gate}\", which waits for no one: give it \"approval\": \"the release manager\" (or true).");
                else if (waits[to] is not { } version) problems.Add($"{which} approves \"{gate}\", but no release waits there: a step {{ \"release\": \"2.1\", \"to\": \"{gate}\" }} comes first.");
                else Enter(to, version, MoveKind.Opens);
            }
            else if (step.Fail is { } text)
            {
                int on = step.On is { } name ? Place(name) : at;
                if (on < 0 || now[on] is not { } version) problems.Add($"{which}: nothing runs {(on < 0 ? "anywhere" : $"on \"{p.Environments[on].Name}\"")} yet that could fail.");
                else
                {
                    trouble[on] = true;
                    (at, broken) = (on, on);
                    moves.Add(new LaneMove(MoveKind.Fails, on, version, null, string.IsNullOrWhiteSpace(text) || Same(text, "true") ? "does not work" : text));
                }
            }
            else if (step.Back is { } back)
            {
                int on = step.On is { } name ? Place(name) : broken >= 0 ? broken : at;
                string? wanted = Same(back, "true") ? on >= 0 && past[on].Count > 0 ? past[on][^1] : null : back.Trim();
                if (on < 0 || now[on] is not { } bad) problems.Add($"{which} goes back, but nothing has been released yet.");
                else if (wanted is null) problems.Add($"{which}: nothing ran on \"{p.Environments[on].Name}\" before {bad}: give that environment the \"version\" it starts with.");
                else if (wanted == bad) problems.Add($"{which}: {bad} already runs on \"{p.Environments[on].Name}\".");
                else if (!past[on].Contains(wanted)) problems.Add($"{which} goes back to {wanted}, which has not been on \"{p.Environments[on].Name}\"{(past[on].Count > 0 ? $" ({string.Join(", ", past[on])} {(past[on].Count == 1 ? "has" : "have")})" : "")}.");
                else
                {
                    moves.Add(new LaneMove(MoveKind.Back, on, wanted, bad));
                    past[on].RemoveRange(past[on].IndexOf(wanted), past[on].Count - past[on].IndexOf(wanted));
                    (now[on], trouble[on], at) = (wanted, false, on);
                    if (broken == on) broken = -1;
                }
            }
            if (moves.Count == before) moves.Add(new LaneMove(MoveKind.Still));
        }
        return (moves, now, problems);
    }

    private static IEnumerable<string> LaneProblems(Pipeline p)
    {
        if (p.Stages.Count > 0 || p.File is not null) yield return "it shows its stages (or its file) or its environments, not both: use two scenes.";
        if (p.Environments.Count > 4) { yield return $"it has {p.Environments.Count} environments, and up to 4 can be read at once."; yield break; }
        if (p.Environments.Any(e => string.IsNullOrWhiteSpace(e.Name))) { yield return "every environment needs a \"name\"."; yield break; }
        if (p.Environments.GroupBy(e => e.Name.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice) { yield return $"two environments are named \"{twice.Key}\"."; yield break; }
        foreach (var e in p.Environments)
            if (e.Icon is { } icon && !Icons.Has(icon)) yield return $"there is no icon \"{icon}\"{(Icons.Near(icon) is { } near ? $"; did you mean \"{near}\"?" : "")}.";
        if (p.Steps.Count == 0) yield return "environments need \"steps\": what is released ([{ \"release\": \"2.1\" }]).";
        foreach (var problem in Follow(p).Problems) yield return problem;
    }

    private static string DescribeLanes(Pipeline p)
    {
        var (moves, running, _) = Follow(p);
        var said = new List<string>();
        foreach (var m in moves)
        {
            string place = m.Place < 0 ? "" : p.Environments[m.Place].Name;
            if (m.Kind == MoveKind.Enters) said.Add($"release {m.Version} goes to {place}");
            else if (m.Kind == MoveKind.Waits) said.Add($"release {m.Version} waits for approval at {place}");
            else if (m.Kind == MoveKind.Opens) said.Add($"it is approved and goes to {place}");
            else if (m.Kind == MoveKind.Fails) said.Add($"on {place} it goes wrong ({m.Text})");
            else if (m.Kind == MoveKind.Back) said.Add($"{place} goes back to {m.Version}");
        }
        string at = string.Join(", ", p.Environments.Select((e, i) => $"{e.Name} {running[i] ?? "nothing"}"));
        if (said.Count == 0) return $"Environments and the release that runs in each: {at}.";
        said[0] = char.ToUpperInvariant(said[0][0]) + said[0][1..];
        return string.Join("; ", said) + $". At the end: {at}.";
    }

    /// <summary>Where the parts of a lane stand.</summary>
    private readonly record struct Lane(DiagramBox Frame, (double X, double Y) Slot, (double X, double Y) Kept, (double X, double Y) Gate, (double X, double Y) Before);

    private static ScenePlan PlanLanes(Pipeline p, PlanInput input)
    {
        int n = Math.Min(4, p.Environments.Count);
        var (moves, _, _) = Follow(p);
        bool tall = input.Tall, noted = p.Steps.Any(s => s.Note is not null);
        var who = p.Environments.Take(n).Select(e => Who(e.Approval)).ToArray();
        const double cardH = 104, room = 254, small = 0.56;
        double cardW, sourceX, sourceY, sheetW, sheetH;
        var lanes = new Lane[n];
        if (tall)
        {
            cardW = 210;
            (sourceX, sourceY) = (346, 96);
            double y = 158;
            for (int i = 0; i < n; i++)
            {
                y += who[i] is null ? 74 : 214;
                lanes[i] = new Lane(new DiagramBox(20, y, 960, 232), (346, y + 122), (842, y + 142), (346, y - 52), (346, y - 128));
                y += 232;
            }
            (sheetW, sheetH) = (1000, y + (noted ? 116 : 24));
        }
        else
        {
            double gaps = who.Select(w => w is null ? 72.0 : room).Sum();
            double wide = Math.Clamp((1660 - 230 - gaps) / n, 236, 340);
            cardW = Math.Min(220, wide - 36);
            double x = cardW + 24, high = 500, top = 24;
            (sourceX, sourceY) = (12 + cardW / 2, top + 178);
            for (int i = 0; i < n; i++)
            {
                x += who[i] is null ? 72 : room;
                lanes[i] = new Lane(new DiagramBox(x, top, wide, high), (x + wide / 2, top + 178), (x + wide / 2, top + 430), (x - 100, top + 178), (x - 100 - cardW * small / 2 - 12, top + 178));
                x += wide;
            }
            (sheetW, sheetH) = (x + 16, Math.Max(top + high + (noted ? 116 : 24), (x + 16) * 0.42));
        }
        var sheet = new FigureSheet(sheetW, sheetH);
        double[] takes = moves.Select(m => m.Kind switch { MoveKind.Still => 0.5, MoveKind.Fails => 0.9, MoveKind.Opens => 1.9, MoveKind.Back => 1.5, _ => 1.7 }).ToArray();
        var at = input.Steps(p.Steps.Select(s => s.At).ToList(), takes, 1, 1.0, 0.9);
        var sounds = new List<(double, string)>();

        Figure Card(string version, double x, double y, string name)
        {
            var card = sheet.Box(x, y, cardW, cardH, version, "head", "line", "ink", 38);
            (card.Font, card.Icon, card.IconSize, card.Shadow, card.Layer, card.Corner, card.Name) = ("bold", "box", 46, true, 3, 14, name);
            return card;
        }

        // The place a new release comes from, and the ways from lane to lane.
        var source = sheet.Label(sourceX, sourceY - cardH / 2 - 26, cardW + 20, "New release", 23, "soft");
        var start = sheet.Box(sourceX, sourceY, cardW, cardH, "", "none", "line");
        (start.Dashed, start.Opacity, start.Corner) = (true, 0.7, 14);
        var frames = new Figure[n];
        var status = new Figure?[n];
        var below = new Figure[n];
        var now = new Figure?[n];
        var kept = new Figure?[n];
        var gates = new Gate?[n];
        for (int i = 0; i < n; i++)
        {
            var place = p.Environments[i];
            var lane = lanes[i];
            var f = lane.Frame;
            frames[i] = sheet.Area(f.X, f.Y, f.W, f.H, "", "panel", "line");
            (frames[i].Corner, frames[i].Name) = (16, "lane " + place.Name);
            string icon = place.Icon ?? (Same(place.Name, "live") || Same(place.Name, "production") ? "globe" : place.Name.Contains("test", StringComparison.OrdinalIgnoreCase) ? "test" : place.Name.Contains("stag", StringComparison.OrdinalIgnoreCase) ? "monitor" : "server");
            var head = tall ? sheet.Label(f.X + 24, f.Y + 42, 260, place.Name, 32, "ink", "left", "bold") : sheet.Label(f.CX, f.Y + 46, f.W - 40, place.Name, 32, "ink", "center", "bold");
            (head.Icon, head.Name) = (icon, "name " + place.Name);
            var runs = tall ? sheet.Label(lane.Slot.X, f.Y + 42, 240, "runs now", 22, "soft") : sheet.Label(lane.Slot.X, lane.Slot.Y - cardH / 2 - 24, f.W - 40, "runs now", 22, "soft");
            if (tall) runs.Y = lane.Slot.Y - cardH / 2 - 20;
            below[i] = sheet.Label(lane.Kept.X, lane.Kept.Y - cardH * small / 2 - 24, tall ? 240 : f.W - 40, "", 22, "soft");
            below[i].Name = "below " + place.Name;
            var empty = sheet.Box(lane.Slot.X, lane.Slot.Y, cardW, cardH, place.Version is null ? "nothing yet" : "", "none", "line", "soft", 22);
            (empty.Dashed, empty.Corner, empty.Opacity) = (true, 14, 0.7);
            if (!string.IsNullOrWhiteSpace(place.Version))
            {
                now[i] = Card(place.Version.Trim(), lane.Slot.X, lane.Slot.Y, $"release {place.Version.Trim()} on {place.Name}");
                status[i] = Status(sheet, lane, tall, true, "works", 0, place.Name);
            }
            else if (Array.FindIndex(moves.ToArray(), m => m.Place == i && m.Kind is MoveKind.Enters or MoveKind.Opens) is >= 0 and var first) empty.Say(at[first] + 0.5, "");
            var link = sheet.Link(i == 0 ? start : frames[i - 1], frames[i], "straight", "line", 4);
            (link.Layer, link.FromSide, link.ToSide) = (-1, tall ? "bottom" : "right", tall ? "top" : "left");
            if (!tall)
            {
                // Level with the cards: the lanes' own middle is lower.
                double shift = (lane.Slot.Y - f.CY) / (f.H / 2);
                (link.FromShift, link.ToShift) = (i == 0 ? 0 : shift, shift);
            }
            else (link.FromShift, link.ToShift) = (i == 0 ? 0 : (lane.Slot.X - f.CX) / (f.W / 2), (lane.Slot.X - f.CX) / (f.W / 2));
            if (who[i] is { } person) gates[i] = new Gate(sheet, lane.Gate.X, lane.Gate.Y, person, !tall, tall ? 420 : 184, place.Name, tall ? 34 : 46);
        }

        var born = new HashSet<string>();
        var carried = new Dictionary<int, Figure>();
        for (int k = 0; k < moves.Count; k++)
        {
            var m = moves[k];
            double t = at[k];
            if (m.Place < 0) continue;
            int i = m.Place;
            var lane = lanes[i];
            string placeName = p.Environments[i].Name;
            double? until = k + 1 < moves.Count ? at[k + 1] : null;
            frames[i].Light(t, until ?? t + takes[k] + 1.2);
            // A card for the release: a new one comes in on the left (or the top); after that a copy leaves the lane it has been on.
            Figure Leave()
            {
                bool first = i == 0 || !born.Contains(m.Version) && now[i - 1]?.Text != m.Version;
                born.Add(m.Version);
                var (x, y) = first ? (sourceX, sourceY) : lanes[i - 1].Slot;
                var card = Card(m.Version, x, y, $"release {m.Version} on {placeName}");
                card.Show(t, first ? "pop" : "none", 0.3);
                return card;
            }
            void Arrive(Figure card, double from, bool fromGate)
            {
                // What ran there makes room, and stays near: it is what can come back.
                if (now[i] is { } old)
                {
                    kept[i]?.Hide(from, 0.25);
                    old.Move(from + 0.2, lane.Kept.X, lane.Kept.Y, 0.6).Grow(from + 0.2, small, 0.6).Paint(from + 0.2, fill: "panel", ink: "soft", seconds: 0.5);
                    below[i].Say(from + 0.5, "the one before");
                    kept[i] = old;
                }
                status[i]?.Hide(from, 0.2);
                card.Move(from + (fromGate ? 0 : 0.3), lane.Slot.X, lane.Slot.Y, 0.8);
                if (fromGate) card.Grow(from, 1, 0.8);
                now[i] = card;
                status[i] = Status(sheet, lane, tall, true, "works", from + (fromGate ? 0.8 : 1.15), placeName);
                sounds.Add((from + 0.3, "swish"));
                sounds.Add((from + 1.1, "tick"));
            }
            switch (m.Kind)
            {
                case MoveKind.Enters: Arrive(Leave(), t, false); break;
                case MoveKind.Waits:
                    var card = Leave();
                    card.Move(t + 0.3, lane.Before.X, lane.Before.Y, 0.8).Grow(t + 0.3, small, 0.8);
                    carried[i] = card;
                    gates[i]?.Notice(t + 1.15);
                    sounds.Add((t + 0.3, "swish"));
                    break;
                case MoveKind.Opens:
                    gates[i]?.Open(t + 0.1, !tall);
                    sounds.Add((t + 0.1, "click"));
                    if (carried.Remove(i, out var waited)) Arrive(waited, t + 0.75, true);
                    // It closes again behind the release.
                    if (moves.Skip(k + 1).Any(x => x.Kind == MoveKind.Waits && x.Place == i)) gates[i]?.Close(at[k + 1 + moves.Skip(k + 1).ToList().FindIndex(x => x.Kind == MoveKind.Waits && x.Place == i)]);
                    break;
                case MoveKind.Fails:
                    now[i]?.Paint(t, fill: "bad-soft", edge: "bad", thick: 4).Pulse(t, 1.05);
                    status[i]?.Hide(t, 0.2);
                    status[i] = Status(sheet, lane, tall, false, m.Text ?? "", t + 0.2, placeName);
                    sounds.Add((t, "hit"));
                    break;
                case MoveKind.Back:
                    // The two change places: the earlier one comes up, the one that failed goes down.
                    var bad = now[i];
                    var good = kept[i]?.Text == m.Version ? kept[i]! : Card(m.Version, lane.Kept.X, lane.Kept.Y, $"release {m.Version} back on {placeName}");
                    if (good != kept[i]) { kept[i]?.Hide(t, 0.2); good.Show(t, "fade", 0.2); }
                    status[i]?.Hide(t, 0.2);
                    bad?.Move(t + 0.15, lane.Kept.X, lane.Kept.Y, 0.8).Grow(t + 0.15, small, 0.8);
                    good.Move(t + 0.15, lane.Slot.X, lane.Slot.Y, 0.8).Grow(t + 0.15, 1, 0.8).Paint(t + 0.15, fill: "head", ink: "ink", seconds: 0.5);
                    below[i].Say(t + 0.5, "taken off");
                    (now[i], kept[i]) = (good, bad);
                    status[i] = Status(sheet, lane, tall, true, "works again", t + 1.0, placeName);
                    sounds.Add((t + 0.15, "whoosh"));
                    sounds.Add((t + 1.0, "ding"));
                    break;
            }
        }
        if (noted)
        {
            var words = sheet.Label(sheetW / 2, sheetH - 50, sheetW - 80, "", 30, "soft", "center", "regular", 2);
            words.Name = "note";
            for (int k = 0; k < p.Steps.Count; k++) if (p.Steps[k].Note is { } text) words.Say(at[k], text);
        }
        return new FigurePlan(sheet) { Steps = at, End = (at.Length > 0 ? at[^1] + takes[^1] : 0.5) + 0.4, Sounds = sounds.OrderBy(s => s.Item1).ToList() };
    }

    /// <summary>How the release in a lane does: a sign and a few words.</summary>
    private static Figure Status(FigureSheet sheet, Lane lane, bool tall, bool works, string text, double at, string place)
    {
        double x = tall ? lane.Slot.X + 146 : lane.Frame.CX, y = tall ? lane.Slot.Y : lane.Slot.Y + 104, wide = tall ? 250 : lane.Frame.W - 32;
        var words = tall ? sheet.Label(x, y, wide, text, 25, works ? "good" : "bad", "left", "semibold", 3) : sheet.Label(x, y, wide, text, 25, works ? "good" : "bad", "center", "semibold", 3);
        (words.Icon, words.Name) = (works ? "tick" : "cross", "status " + place);
        if (at > 0) words.Show(at, "fade", 0.3);
        return words;
    }
}
