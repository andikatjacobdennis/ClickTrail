using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

internal sealed record ServiceLink(int From, int To, string? Text, bool Both, bool Dashed);

/// <summary>How a part of a system does: a state, and the words beside its dot.</summary>
internal readonly record struct ServiceHealth(string State, string Word)
{
    public static readonly IReadOnlyList<string> States = new[] { "up", "slow", "down", "starting" };

    /// <summary>"down: disk full" is down, with those words; null when it is not a state.</summary>
    public static ServiceHealth? Read(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        int colon = text.IndexOf(':');
        string state = (colon < 0 ? text : text[..colon]).Trim().ToLowerInvariant(), words = colon < 0 ? "" : text[(colon + 1)..].Trim();
        if (!States.Contains(state)) return null;
        return new ServiceHealth(state, words.Length > 0 ? words : state switch { "up" => "works", "slow" => "slow", "down" => "down", _ => "starts" });
    }

    public string Ink => State switch { "up" => "good", "slow" => "warn", "down" => "bad", _ => "info" };
    public string Icon => State switch { "up" => "tick", "slow" => "hourglass", "down" => "cross", _ => "refresh" };
}

/// <summary>The system as it stands after a step: which boxes are there, how each does, how many copies run, and what it all costs.</summary>
internal sealed record ServiceState(IReadOnlyList<bool> There, IReadOnlyList<ServiceHealth?> Health, IReadOnlyList<int> Copies, double Cost);

internal sealed record ServiceNet(IReadOnlyList<ServiceBox> Boxes, IReadOnlyList<ServiceLink> Links, IReadOnlyList<string> Problems)
{
    public int Find(string? name) => Enumerable.Range(0, Boxes.Count).FirstOrDefault(i => name is not null && string.Equals(Boxes[i].Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase), -1);
}

/// <summary>A stretch of the request: the moments of a run from one up to (not with) another.</summary>
internal sealed record RequestBeat(int Run, int From, int To);

/// <summary>The parts of a system: boxes laid out by themselves, their health, their cost, and one request on its way through them.</summary>
public sealed partial class ServicesFamily
{
    private const int MostBoxes = 12, MostCalls = 9;

    [GeneratedRegex(@"\s*(<-->|<->|-->|->|↔|→)\s*")]
    private static partial Regex Arrow();

    /// <summary>The boxes that are given and those that only stand in a link or a call, and who calls whom.</summary>
    internal static ServiceNet ReadNet(Services v)
    {
        var problems = new List<string>();
        var boxes = v.Boxes.ToList();
        var links = new List<ServiceLink>();
        int Box(string name)
        {
            int i = boxes.FindIndex(b => Same(b.Name, name));
            if (i >= 0) return i;
            boxes.Add(new ServiceBox { Name = name.Trim() });
            return boxes.Count - 1;
        }
        foreach (var line in v.Links)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            string? text = null;
            string rest = line.Trim();
            if (Regex.Match(rest, @":\s") is { Success: true } colon) (text, rest) = (rest[(colon.Index + 1)..].Trim(), rest[..colon.Index]);
            var parts = Arrow().Split(rest);
            if (parts.Length < 3 || parts.Where((_, i) => i % 2 == 0).Any(string.IsNullOrWhiteSpace)) { problems.Add($"the link \"{line.Trim()}\" is written \"Web -> Orders\", with words after a colon if you like: \"Web -> Orders: reads\"."); continue; }
            for (int i = 0; i + 2 < parts.Length; i += 2)
            {
                int from = Box(parts[i]), to = Box(parts[i + 2]);
                if (from == to) problems.Add($"\"{parts[i].Trim()}\" cannot be linked to itself.");
                else links.Add(new ServiceLink(from, to, i + 4 > parts.Length ? text : null, parts[i + 1].StartsWith('<') || parts[i + 1] == "↔", parts[i + 1].Contains("--")));
            }
        }
        if (v.Request is { } request)
        {
            void Calls(ServiceCall call)
            {
                if (string.IsNullOrWhiteSpace(call.To)) return;
                int from = Box(call.To);
                foreach (var next in call.Calls)
                {
                    if (string.IsNullOrWhiteSpace(next.To)) continue;
                    int to = Box(next.To);
                    if (from != to && !links.Any(l => l.From == from && l.To == to || l.From == to && l.To == from)) links.Add(new ServiceLink(from, to, null, false, false));
                    Calls(next);
                }
            }
            if (!string.IsNullOrWhiteSpace(request.From) && !string.IsNullOrWhiteSpace(request.To) && !Same(request.From, request.To))
            {
                int from = Box(request.From), to = Box(request.To);
                if (!links.Any(l => l.From == from && l.To == to || l.From == to && l.To == from)) links.Insert(0, new ServiceLink(from, to, null, false, false));
            }
            Calls(request);
        }
        return new ServiceNet(boxes, links, problems);
    }

    private static readonly (string[] Words, string Icon)[] Looks =
    {
        (new[] { "database", " db", "sql" }, "database"), (new[] { "storage", "files", "bucket", "disk" }, "folder"), (new[] { "queue", "topic", "stream", " bus" }, "list"),
        (new[] { "cache", "memory" }, "bolt"), (new[] { "phone", "mobile", " app" }, "phone"), (new[] { "laptop", "computer", "desktop" }, "laptop"),
        (new[] { "browser", " web", "website", "internet" }, "globe"), (new[] { "users", "customers", "people", "visitors" }, "users"), (new[] { "user", "customer", "client", "visitor" }, "user"),
        (new[] { "cloud" }, "cloud"), (new[] { "mail", "message", "letter" }, "mail"), (new[] { "payment", "bank", "bill", "invoice", "price" }, "money"), (new[] { "login", "sign-in", "identity", "account" }, "key"),
        (new[] { "gateway", "balancer", "router", "proxy" }, "branch"), (new[] { "search" }, "search"), (new[] { "log", "metric", "report" }, "chart"), (new[] { "worker", "job", "function" }, "gear"),
        (new[] { "stock", "warehouse", "package", "parcel" }, "box"), (new[] { "basket", "cart", "shop" }, "cart"),
    };

    /// <summary>The icon of a box: its own, or the one its name asks for.</summary>
    internal static string IconOf(ServiceBox box) => box.Icon ?? (Looks.FirstOrDefault(l => l.Words.Any(w => (" " + box.Name.ToLowerInvariant()).Contains(w, StringComparison.Ordinal))).Icon ?? "server");

    /// <summary>People and their devices are not parts whose health is told, unless it is given.</summary>
    private static bool Outside(ServiceBox box) => IconOf(box) is "phone" or "user" or "users" or "laptop";

    /// <summary>The steps as they are played: a request without any runs through once.</summary>
    private static IReadOnlyList<ServiceStep> StepsOf(Services v) => v.Steps.Count > 0 ? v.Steps : v.Request is not null ? new[] { new ServiceStep { Run = "all" } } : Array.Empty<ServiceStep>();

    /// <summary>The system at the start and after each step.</summary>
    internal static (IReadOnlyList<ServiceState> States, IReadOnlyList<string> Problems) States(Services v, ServiceNet net)
    {
        int n = net.Boxes.Count;
        var problems = new List<string>();
        string names = Quoted(net.Boxes.Select(b => b.Name));
        var steps = StepsOf(v);
        var there = Enumerable.Range(0, n).Select(i => !steps.Any(s => s.Add?.Any(a => Same(a, net.Boxes[i].Name)) == true)).ToArray();
        bool told = net.Boxes.Any(b => b.Health is not null && !Same(b.Health, "none")) || steps.Any(s => s.Health is { Count: > 0 });
        var health = net.Boxes.Select(b => Same(b.Health, "none") ? null : ServiceHealth.Read(b.Health) ?? (told && !Outside(b) ? ServiceHealth.Read("up") : null)).ToArray();
        var copies = net.Boxes.Select(b => Math.Max(1, b.Copies)).ToArray();
        var states = new List<ServiceState>();
        void Keep() => states.Add(new ServiceState(there.ToArray(), health.ToArray(), copies.ToArray(), Enumerable.Range(0, n).Where(i => there[i]).Sum(i => (net.Boxes[i].Cost ?? 0) * copies[i])));
        Keep();
        for (int k = 0; k < steps.Count; k++)
        {
            var step = steps[k];
            int Named(string? name, string what)
            {
                int i = net.Find(name);
                if (i < 0) problems.Add($"step {k + 1}: \"{what}\" names \"{name}\", which is not a box ({names}).");
                return i;
            }
            foreach (var name in (step.Add ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)))
                if (Named(name, "add") is >= 0 and var i) { if (there[i]) problems.Add($"step {k + 1} adds \"{net.Boxes[i].Name}\", which is already there."); there[i] = true; }
            foreach (var name in (step.Remove ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)))
                if (Named(name, "remove") is >= 0 and var i) { if (!there[i]) problems.Add($"step {k + 1} removes \"{net.Boxes[i].Name}\", which is not there."); there[i] = false; }
            foreach (var (name, state) in step.Health ?? new())
                if (Named(name, "health") is >= 0 and var i)
                {
                    if (ServiceHealth.Read(state) is { } now) health[i] = now;
                    else problems.Add($"step {k + 1}: \"{state}\" is not how a box can do: \"up\", \"slow\", \"down\" or \"starting\", with words of your own after a colon (\"down: disk full\").");
                }
            foreach (var (name, count) in step.Copies ?? new())
                if (Named(name, "copies") is >= 0 and var i)
                {
                    if (count is < 1 or > 99) problems.Add($"step {k + 1}: \"copies\" of \"{net.Boxes[i].Name}\" must be 1 to 99 (\"remove\" takes it away).");
                    copies[i] = Math.Max(1, count);
                }
            foreach (var name in (step.Focus ?? new()).Where(x => !string.IsNullOrWhiteSpace(x))) Named(name, "focus");
            Keep();
        }
        return (states, problems);
    }

    /// <summary>The request's runs, and which part of which each step shows. After its end it can be sent again: it then meets the services as they are by then.</summary>
    internal static (IReadOnlyList<RequestRun> Runs, IReadOnlyList<RequestBeat?> Beats, IReadOnlyList<string> Problems) Follow(Services v, ServiceNet net, IReadOnlyList<ServiceState> states)
    {
        var steps = StepsOf(v);
        var problems = new List<string>();
        var runs = new List<RequestRun>();
        var beats = new RequestBeat?[steps.Count];
        int at = 0;
        for (int k = 0; k < steps.Count; k++)
        {
            if (steps[k].Run is not { } to) continue;
            if (v.Request is not { } request) { problems.Add($"step {k + 1} runs \"{to}\", but there is no \"request\" to follow."); continue; }
            if (runs.Count == 0 || at >= runs[^1].Moments.Count)
            {
                var now = states[k + 1];
                runs.Add(ServiceRequests.Run(request, name => net.Find(name) is >= 0 and var i && now.Health[i]?.State == "down"));
                at = 0;
            }
            var run = runs[^1];
            int end = run.Moments.Count;
            if (!All(to))
            {
                if (!run.Spans.Any(s => Same(s.Call.To, to)))
                {
                    problems.Add($"step {k + 1} runs \"{to}\", which the request does not call ({Quoted(run.Spans.Select(s => s.Call.To).Distinct(StringComparer.OrdinalIgnoreCase))}, or \"all\").");
                    continue;
                }
                int answer = Enumerable.Range(at, run.Moments.Count - at).FirstOrDefault(m => run.Moments[m].Answers.Any(i => Same(run.Spans[i].Call.To, to)), -1);
                if (answer < 0 && run.Spans.Any(s => s.Made && Same(s.Call.To, to))) problems.Add($"step {k + 1} runs \"{to}\", which has already answered by then: put the steps in the order the services answer.");
                if (answer >= 0) end = answer + 1;
            }
            beats[k] = new RequestBeat(runs.Count - 1, at, end);
            at = end;
        }
        return (runs, beats, problems);
    }

    private static IEnumerable<string> NetProblems(Services v)
    {
        foreach (var strange in Strangers(v, "boxes", "add", "remove", "health", "copies", "focus", "run")) yield return strange;
        if (v.Boxes.Any(b => string.IsNullOrWhiteSpace(b.Name))) { yield return "every box needs a \"name\"."; yield break; }
        if (v.Boxes.GroupBy(b => b.Name.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice) { yield return $"two boxes are named \"{twice.Key}\": give each its own name."; yield break; }
        foreach (var b in v.Boxes)
        {
            if (b.Icon is { } icon && !Icons.Has(icon)) yield return $"\"{b.Name}\": there is no icon \"{icon}\"{(Icons.Near(icon) is { } near ? $"; did you mean \"{near}\"?" : "")}.";
            if (b.Health is not null && !Same(b.Health, "none") && ServiceHealth.Read(b.Health) is null) yield return $"\"{b.Name}\": \"{b.Health}\" is not how a box can do: \"up\", \"slow\", \"down\" or \"starting\", with words of your own after a colon (\"down: disk full\").";
            if (b.Copies is < 1 or > 99) yield return $"\"{b.Name}\": \"copies\" must be 1 to 99.";
            if (b.Cost is < 0 or double.NaN) yield return $"\"{b.Name}\": \"cost\" must be 0 or more.";
            if ((b.Settings?.Count ?? 0) + (b.Secrets?.Count ?? 0) > 4) yield return $"\"{b.Name}\" has more than 4 settings and secrets: show the ones that matter.";
            foreach (var s in b.Secrets ?? new()) if (s.Wrong is { } wrong) yield return $"\"{b.Name}\", \"secrets\": {wrong}";
            foreach (var s in b.Secrets ?? new()) if (s.Wrong is null && string.IsNullOrWhiteSpace(s.Name)) yield return $"\"{b.Name}\": each of its \"secrets\" needs its name.";
        }
        if (v.Cost is not null && v.Boxes.All(b => b.Cost is null)) yield return "\"cost\" is given, but no box has one: { \"name\": \"Web\", \"cost\": 1200 }.";
        if (v.Request is { } request)
        {
            var calls = ServiceRequests.Calls(request).ToList();
            if (calls.Any(c => string.IsNullOrWhiteSpace(c.To))) { yield return "every call of the \"request\" needs \"to\": the service it goes to."; yield break; }
            if (calls.Any(c => c.Ms is < 0 or double.NaN || c.After is < 0 or double.NaN)) yield return "the times of the \"request\" (\"ms\", \"after\") must be 0 or more.";
            if (calls.Count > MostCalls) yield return $"the request makes {calls.Count} calls, and up to {MostCalls} can be read at once: leave out the small ones.";
            if (calls.Sum(c => c.Ms + c.After) <= 0) yield return "the \"request\" needs times: \"ms\" is how long each service works itself, in milliseconds.";
            if (calls.Skip(1).FirstOrDefault(c => c.From is not null) is { } odd) yield return $"\"from\" goes with the request itself; the call to \"{odd.To}\" is made by the service it stands in.";
            if (v.Steps.Count > 0 && v.Steps.All(s => s.Run is null)) yield return "the \"request\" is never sent: a step { \"run\": \"all\" } does it.";
        }
        var net = ReadNet(v);
        foreach (var problem in net.Problems) yield return problem;
        if (net.Boxes.Count > MostBoxes) { yield return $"it has {net.Boxes.Count} boxes, and up to {MostBoxes} can be read at once."; yield break; }
        var (states, wrong2) = States(v, net);
        foreach (var problem in wrong2) yield return problem;
        foreach (var problem in Follow(v, net, states).Problems) yield return problem;
    }

    private static string DescribeNet(Services v)
    {
        var net = ReadNet(v);
        var states = States(v, net).States;
        string said = "The parts of a system: " + string.Join(", ", net.Boxes.Select(b => b.Name)) + ".";
        foreach (var group in net.Links.GroupBy(l => l.From)) said += $" {net.Boxes[group.Key].Name} calls {string.Join(" and ", group.Select(l => net.Boxes[l.To].Name))}.";
        for (int k = 1; k < states.Count; k++)
            for (int i = 0; i < net.Boxes.Count; i++)
                if (states[k].Health[i] is { } now && states[k - 1].Health[i] is var before && now != before) said += now.State == "up" ? $" {net.Boxes[i].Name} works{(before is null ? "" : " again")}." : $" {net.Boxes[i].Name}: {now.Word}.";
        foreach (var run in Follow(v, net, states).Runs)
            said += run.Fails ? $" A request fails after {Ms(run.Total)}." : $" A request takes {Ms(run.Total)}; {run.Slowest.Name} takes the most of it, {Ms(run.Slowest.Works)}.";
        if (net.Boxes.Any(b => b.Cost is not null)) said += $" Together they cost {Money(v, states[^1].Cost)}{(v.Cost?.Per is { Length: > 0 } per ? " " + per : "")}.";
        return said;
    }

    internal static string Ms(double ms, NumberStyle? numbers = null) => (numbers ?? NumberStyle.Plain).Restyled(ms >= 1000 ? Math.Round(ms / 1000, 2).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " s" : Math.Round(ms).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " ms");
    private static string Money(Services v, double amount, NumberStyle? style = null) => Elements.Number(Math.Round(amount, v.Cost?.Decimals ?? 0), v.Cost?.Decimals ?? 0, v.Cost?.Prefix, v.Cost?.Suffix, style);

    // ------------------------------------------------------------------ the picture

    private const double Ride = 0.5;

    /// <summary>Where the parts of a box stand in it: its icon beside its words, or over them (narrower, for systems with many columns).</summary>
    private sealed class Card
    {
        public const double Small = 22, Big = 28, Line = 32;
        private readonly bool _text, _health;
        private readonly double _names, _lines;
        public bool Over { get; }
        public double W { get; }
        public double H { get; }
        /// <summary>The part over the settings.</summary>
        public double Head { get; }
        public IReadOnlyList<(string Name, string Value, bool Secret)> Rows { get; }

        /// <param name="health">The words it will ever say about how it does.</param>
        public Card(ServiceBox b, IReadOnlyList<string> health, bool over, double most)
        {
            (Over, _text, _health) = (over, b.Text is { Length: > 0 }, health.Count > 0);
            Rows = (b.Settings ?? new()).Select(s => (s.Key, s.Value ?? "", false)).Concat((b.Secrets ?? new()).Where(s => !string.IsNullOrWhiteSpace(s.Name)).Select(s => (s.Name!, SecretText.Dots, true))).ToList();
            double words = Math.Max(FigureKit.WidthOf(b.Name, Big) * 1.07, Math.Max(FigureKit.WidthOf(b.Text ?? "", Small), health.Select(h => 34 + FigureKit.WidthOf(h, Small) * 1.05).DefaultIfEmpty(0).Max()));
            _names = Rows.Select(r => FigureKit.WidthOf(r.Name, 20, true) * 1.03 + (r.Secret ? 26 : 0)).DefaultIfEmpty(0).Max();
            double rows = Rows.Count == 0 ? 0 : 18 + _names + 14 + Rows.Max(r => FigureKit.WidthOf(r.Value, 20, true)) * 1.03 + 18;
            W = Math.Clamp(Math.Max(over ? words + 44 : 80 + words + 22, rows), over ? 150 : 172, most);
            _lines = 36 + (_text ? 30 : 0) + (_health ? 34 : 0);
            Head = over ? 16 + 46 + 6 + _lines + 14 : Math.Max(86, 26 + _lines);
            H = Head + (Rows.Count > 0 ? 14 + Rows.Count * Line : 0);
        }

        // All from the box's middle.
        private double Top => -H / 2;
        public (double X, double Y) Icon => Over ? (0, Top + 39) : (-W / 2 + 43, Top + Head / 2);
        private double First => Over ? Top + 68 : Top + (Head - _lines) / 2;
        public double NameY => First + 18;
        public double TextY => First + 36 + 15;
        public double HealthY => First + 36 + (_text ? 30 : 0) + 17;
        /// <summary>The middle and the width of its lines of words.</summary>
        public (double X, double W) Words => Over ? (0, W - 28) : ((80 - 14) / 2.0, W - 80 - 14);
        public double RowY(int r) => Top + Head + 6 + (r + 0.5) * Line;
        public double RowName => -W / 2 + 18;
        public double RowValue => -W / 2 + 18 + _names + 14;
        /// <summary>Where the dot stands and its word starts: at the left of the words, or both together in the middle.</summary>
        public (double Dot, double Word) Health(string word)
        {
            double left = Over ? -(34 + FigureKit.WidthOf(word, Small) * 1.05) / 2 : -W / 2 + 80;
            return (left + 11.5, left + 34);
        }
    }

    /// <summary>Everything in its place, for one way of setting the boxes.</summary>
    private sealed record NetLayout(IReadOnlyList<Card> Cards, LayeredLayout Laid, double W, double H, double X, double Y, DiagramBox Costs, DiagramBox Panel, double Seen);

    private static NetLayout Arrange(ServiceNet net, IReadOnlyList<ServiceState> states, bool over, bool tall, bool noted, int spans)
    {
        int n = net.Boxes.Count;
        var cards = Enumerable.Range(0, n).Select(i => new Card(net.Boxes[i], states.Select(s => s.Health[i]).Where(h => h is not null).Select(h => h!.Value.Word).Distinct().ToList(), over, tall ? 440 : 400)).ToList();
        double words = net.Links.Where(l => l.Text is not null).Select(l => FigureKit.WidthOf(l.Text!, 22) * 1.05 + 14).DefaultIfEmpty(0).Max();
        bool across = !tall, more = states.Any(s => s.Copies.Any(c => c > 1));
        var laid = DiagramLayout.Layered(cards.Select(c => (c.W, c.H)).ToList(), net.Links.Select(l => (l.From, l.To)).ToList(), across,
            across ? Math.Clamp(words + 62, over ? 84 : 100, 300) : words > 0 ? 116 : 84, (across ? 38 : 34) + (more ? 14 : 0), null, null, null, tall ? 0.9 : 1.9);

        // The boxes, their cost beside (or under) them, the request's bars below, and a line of words.
        int priced = net.Boxes.Count(b => b.Cost is not null);
        bool costs = priced > 0;
        double panel = spans > 0 ? 62 + spans * BarRow + 56 : 0, costW = tall ? 640 : 390, costH = 80 + priced * 44, under = noted ? 100 : 18, x, y = more ? 40 : 26, w, h;
        DiagramBox costsAt, panelAt;
        if (tall)
        {
            w = Math.Max(spans > 0 ? 900 : costs ? 720 : 620, laid.Width + 40);
            costW = Math.Min(costW, w - 60);
            x = (w - laid.Width) / 2;
            double below = y + laid.Height + 30;
            costsAt = new DiagramBox((w - costW) / 2, below, costW, costH);
            if (costs) below += costH + 28;
            panelAt = new DiagramBox(20, below, w - 40, panel);
            h = below + panel + under;
        }
        else
        {
            double beside = costs ? costW + 60 : 0, first = y;
            w = Math.Max(spans > 0 ? 1440 : 1080, laid.Width + 48 + beside);
            x = (w - beside - laid.Width) / 2;
            double high = Math.Max(laid.Height, costs ? costH : 0);
            costsAt = new DiagramBox(w - costW - 20, first + (high - costH) / 2, costW, costH);
            y = first + (high - laid.Height) / 2;
            panelAt = new DiagramBox(24, first + high + 32, w - 48, panel);
            h = first + high + (spans > 0 ? 32 + panel : 0) + under;
            if (h < w * 0.4)
            {
                double down = (w * 0.4 - h) / 2;
                (y, costsAt, panelAt, h) = (y + down, costsAt with { Y = costsAt.Y + down }, panelAt with { Y = panelAt.Y + down }, w * 0.4);
            }
        }
        return new NetLayout(cards, laid, w, h, x, y, costsAt, panelAt, tall ? Math.Min(950 / w, 1130 / h) : Math.Min(1700 / w, 820 / h));
    }

    private const double BarRow = 44;

    private static ScenePlan PlanNet(Services v, PlanInput input)
    {
        var net = ReadNet(v);
        var steps = StepsOf(v);
        var states = States(v, net).States;
        var (runs, beats, _) = Follow(v, net, states);
        int n = net.Boxes.Count;
        if (n == 0) return new FigurePlan(new FigureSheet()) { End = 1 };
        bool tall = input.Tall, across = !tall;

        // The way of setting the boxes in which they are seen larger; beside their icons when it is much the same.
        int spans = runs.Count > 0 ? runs[0].Spans.Count : 0;
        var beside = Arrange(net, states, false, tall, Noted(v), spans);
        var stacked = Arrange(net, states, true, tall, Noted(v), spans);
        var place = stacked.Seen > beside.Seen * 1.06 ? stacked : beside;
        var laid = place.Laid;
        var sheet = new FigureSheet(place.W, place.H);
        var sounds = new List<(double, string)>();
        var boxes = Enumerable.Range(0, n).Select(i => Box(sheet, net.Boxes[i], place.Cards[i], place.X + laid.Centres[i].X, place.Y + laid.Centres[i].Y)).ToArray();

        // The lines between them, past the boxes of the columns they cross, each with its own place on a side.
        var ways = net.Links.Select(_ => new List<Figure>()).ToList();
        var along = net.Links.Select(_ => new List<Figure>()).ToList();
        var ends = new Dictionary<(int Box, string Side), List<(int Link, bool Start, double Toward)>>();
        var stops = new List<List<DiagramBox>>();
        var sides = new List<(string From, string To)>();
        for (int k = 0; k < net.Links.Count; k++)
        {
            var link = net.Links[k];
            int la = laid.LayerOf[link.From], lb = laid.LayerOf[link.To];
            bool forward = la <= lb, round = la == lb || !forward && !laid.Passes.ContainsKey((link.To, link.From)) && la - lb > 1;
            var between = new List<DiagramBox>();
            if (!round && laid.Passes.TryGetValue(forward ? (link.From, link.To) : (link.To, link.From), out var places))
                for (int j = 0; j < places.Count; j++)
                {
                    var band = laid.Bands[Math.Min(la, lb) + 1 + j];
                    between.Add(across ? new DiagramBox(place.X + band.From - 6, place.Y + places[j] - 4, band.To - band.From + 12, 8) : new DiagramBox(place.X + places[j] - 4, place.Y + band.From - 6, 8, band.To - band.From + 12));
                }
            if (!forward) between.Reverse();
            stops.Add(between);
            string a = round ? across ? "bottom" : "right" : across ? forward ? "right" : "left" : forward ? "bottom" : "top", z = round ? a : across ? forward ? "left" : "right" : forward ? "top" : "bottom";
            sides.Add((a, z));
            double Along(double cx, double cy) => a is "left" or "right" ? cy : cx;
            void End(int box, string side, bool start, double toward) { if (!ends.TryGetValue((box, side), out var list)) ends[(box, side)] = list = new(); list.Add((k, start, toward)); }
            End(link.From, a, true, between.Count > 0 ? Along(between[0].CX, between[0].CY) : Along(boxes[link.To].X, boxes[link.To].Y));
            End(link.To, z, false, between.Count > 0 ? Along(between[^1].CX, between[^1].CY) : Along(boxes[link.From].X, boxes[link.From].Y));
        }
        double Shift(int box, string side, int link, bool start)
        {
            var list = ends[(box, side)].OrderBy(e => e.Toward).ThenBy(e => e.Link).ToList();
            int i = list.FindIndex(e => e.Link == link && e.Start == start);
            return ((i + 1.0) / (list.Count + 1) * 2 - 1) * 0.86;
        }
        for (int k = 0; k < net.Links.Count; k++)
        {
            var link = net.Links[k];
            Figure Nothing(double x, double y, double w, double h) { var f = sheet.Box(x, y, w, h, "", "none", "none"); f.Shape = "none"; along[k].Add(f); return f; }
            var points = stops[k].Select(s => Nothing(s.CX, s.CY, s.W, s.H)).ToList();
            var chain = points.Prepend(boxes[link.From]).Append(boxes[link.To]).ToList();
            bool ahead = laid.LayerOf[link.From] <= laid.LayerOf[link.To];
            for (int j = 1; j < chain.Count; j++)
            {
                bool first = j == 1, last = j == chain.Count - 1;
                var f = sheet.Link(chain[j - 1], chain[j], "curve", "soft", 3, last ? "arrow" : "none");
                (f.FromSide, f.ToSide, f.Dashed, f.Layer) = (sides[k].From, sides[k].To, link.Dashed, -1);
                if (link.Both && first) f.Tail = "arrow";
                f.FromShift = first ? Shift(link.From, sides[k].From, k, true) : 0;
                f.ToShift = last ? Shift(link.To, sides[k].To, k, false) : 0;
                f.Name = first ? $"link {net.Boxes[link.From].Name} {net.Boxes[link.To].Name}" : "";
                ways[k].Add(f);
                if (last) continue;
                // Straight through the column it crosses.
                var p = points[j - 1];
                var one = across ? Nothing(p.X - p.W / 2, p.Y, 1, 1) : Nothing(p.X, p.Y - p.H / 2, 1, 1);
                var two = across ? Nothing(p.X + p.W / 2, p.Y, 1, 1) : Nothing(p.X, p.Y + p.H / 2, 1, 1);
                var through = sheet.Link(ahead ? one : two, ahead ? two : one, "straight", "soft", 3, "none");
                (through.Dashed, through.Layer, through.Gap) = (link.Dashed, -1, -4);
                ways[k].Add(through);
            }
            if (link.Text is not { Length: > 0 } text) continue;
            // The line stops at its words, also when they are only seen faintly.
            var middle = ways[k][ways[k].Count / 2];
            var patch = sheet.Box(0, 0, FigureKit.WidthOf(text, 22) * 0.94, 26, "", "back", "none").Ride(middle, 0, 0, 0.5, 0.5);
            (patch.Corner, patch.Layer, patch.Name) = (4, 0, "patch");
            var label = sheet.On(middle, text, 22, 0.5, FigureKit.WidthOf(text, 22) * 1.05 + 22, "ink");
            (label.H, label.Layer, label.Name) = (38, 0, "words " + text);
            along[k].AddRange(new[] { patch, label });
        }

        // When everything happens.
        var takes = new double[steps.Count];
        var rates = runs.Select(r => Math.Clamp(2.4 + r.Moments.Count * 0.22, 3, 6.5) / Math.Max(1e-9, r.Total)).ToList();
        bool Rides(RequestRun run, CallMoment m) => m.Calls.Concat(m.Answers).Any(i => run.Spans[i].Parent >= 0 || v.Request!.From is { Length: > 0 });
        double Reads(RequestRun run, double rate, double from, double to) => to - from <= 1e-9 ? 0 : Math.Max(0.22, (to - from) * rate);
        for (int k = 0; k < steps.Count; k++)
        {
            takes[k] = steps[k].Health is { Count: > 0 } || steps[k].Copies is { Count: > 0 } ? 0.9 : 0.6;
            if (beats[k] is not { } b) continue;
            var run = runs[b.Run];
            double now = b.From == 0 ? 0 : run.Moments[b.From - 1].At, all = 0.3;
            for (int m = b.From; m < b.To; m++) { all += Reads(run, rates[b.Run], now, run.Moments[m].At) + (Rides(run, run.Moments[m]) ? Ride : 0); now = run.Moments[m].At; }
            takes[k] = Math.Max(takes[k], all + 0.4);
        }
        var at = input.Steps(steps.Select(s => s.At).ToList(), takes, 1, 1.0, 1.0);

        // How strongly each box is seen after each step: what is not there not at all, and quietly when the words are about others.
        var lit = steps.Select(s => (s.Focus ?? new()).Select(net.Find).Where(i => i >= 0).ToHashSet()).ToList();
        double Seen(int k, int i) => !states[k].There[i] ? 0 : k > 0 && lit[k - 1].Count > 0 && !lit[k - 1].Contains(i) ? 0.35 : 1;
        for (int i = 0; i < n; i++)
        {
            bool came = Seen(0, i) > 0;
            if (!came) boxes[i].Opacity = 0;
            for (int k = 1; k <= steps.Count; k++)
            {
                double before = Seen(k - 1, i), now = Seen(k, i), t = at[k - 1];
                if (before != now && !came) { boxes[i].Show(t, "pop", 0.5); if (now < 1) boxes[i].Fade(t + 0.5, now); came = true; }
                else if (before != now) boxes[i].Fade(t, now);
                if (states[k].There[i] != states[k - 1].There[i]) sounds.Add((t, states[k].There[i] ? "pop" : "whoosh"));
                if (lit[k - 1].Contains(i) && now > 0) boxes[i].Light(t, k < steps.Count ? at[k] : t + takes[k - 1] + 1.5);
            }
            Dress(sheet, net.Boxes[i], boxes[i], place.Cards[i], i, states, at, sounds);
        }
        // A line, with its words, is seen as strongly as the weaker of the boxes it joins.
        for (int k = 0; k < net.Links.Count; k++)
        {
            double Weaker(int step) => Math.Min(Seen(step, net.Links[k].From), Seen(step, net.Links[k].To));
            foreach (var f in along[k])
            {
                double Shown(int step) => f.Name == "patch" && Weaker(step) > 0 ? 1 : Weaker(step);
                f.Opacity = Shown(0);
                for (int s = 1; s <= steps.Count; s++) if (Shown(s) != Shown(s - 1)) f.Fade(at[s - 1] + (Weaker(s - 1) == 0 ? 0.3 : 0), Shown(s));
            }
        }
        if (net.Boxes.Any(b => b.Cost is not null)) Costs(sheet, v, net, states, at, place.Costs, input.Numbers);
        double end = steps.Count > 0 ? at[^1] + takes[^1] : 1;
        if (runs.Count > 0)
            end = Math.Max(end, Request(sheet, v, net, boxes, ways, runs, beats, rates, at, place.Panel, tall, sounds, Rides, Reads,
                (i, t) => EdgeOf(states[at.Count(a => a <= t + 1e-6)].Health[i]), input.Numbers));
        Notes(sheet, v, at);
        return new FigurePlan(sheet) { Steps = at, End = end + 0.4, Sounds = sounds.OrderBy(s => s.Item1).ToList() };
    }

    /// <summary>The edge of a box says how it does as well: red when it is down, amber when it is slow.</summary>
    private static (string Edge, double Thick) EdgeOf(ServiceHealth? health) => health?.State switch { "down" => ("bad", 3.5), "slow" => ("warn", 3.5), _ => ("line", 2) };

    /// <summary>A box with what stays the same on it: its icon, its name, a few words, its settings.</summary>
    private static Figure Box(FigureSheet sheet, ServiceBox b, Card card, double x, double y)
    {
        var box = sheet.Box(x, y, card.W, card.H, "", "panel", "line");
        (box.Corner, box.Shadow, box.Layer, box.Name) = (14, true, 1, "box " + b.Name);
        sheet.Icon(x + card.Icon.X, y + card.Icon.Y, card.Over ? 46 : 42, IconOf(b), "accent").On(box).Layer = 2;
        string align = card.Over ? "center" : "left";
        double wordsX = card.Over ? x : x + card.Words.X - card.Words.W / 2;
        var title = sheet.Label(wordsX, y + card.NameY, card.Words.W, b.Name, Card.Big, "ink", align, "semibold").On(box);
        (title.Layer, title.Name) = (2, "name " + b.Name);
        if (b.Text is { Length: > 0 } text) sheet.Label(wordsX, y + card.TextY, card.Words.W, text, Card.Small, "soft", align).On(box).Layer = 2;
        for (int r = 0; r < card.Rows.Count; r++)
        {
            var (name, value, secret) = card.Rows[r];
            double ry = y + card.RowY(r), from = x + card.RowName;
            if (r == 0) sheet.Line(x - card.W / 2 + 14, y - card.H / 2 + card.Head, x + card.W / 2 - 14, y - card.H / 2 + card.Head, "line", 1.5).On(box).Layer = 2;
            if (secret) sheet.Icon(from + 9, ry, 20, "key", "warn").On(box).Layer = 2;
            sheet.Label(from + (secret ? 26 : 0), ry, FigureKit.WidthOf(name, 20, true) * 1.04, name, 20, "soft", "left", "code").On(box).Layer = 2;
            var says = sheet.Label(x + card.RowValue, ry, card.W / 2 - 10 - card.RowValue, value, 20, "ink", "left", "code").On(box);
            (says.Layer, says.Name) = (2, $"{(secret ? "secret" : "setting")} {name}");
        }
        return box;
    }

    /// <summary>What changes on a box: how it does, and how many copies run.</summary>
    private static void Dress(FigureSheet sheet, ServiceBox b, Figure box, Card card, int i, IReadOnlyList<ServiceState> states, double[] at, List<(double, string)> sounds)
    {
        // Its health: a dot with a sign, and words.
        if (states.Any(s => s.Health[i] is not null))
        {
            double y = box.Y + card.HealthY, wide = card.W + 60;
            var dot = sheet.Box(box.X, y, 23, 23, "", "none", "none").On(box);
            (dot.Shape, dot.Layer, dot.Name) = ("circle", 2, "dot " + b.Name);
            var word = sheet.Label(box.X, y, wide, "", Card.Small, "soft", "left", "semibold").On(box);
            (word.Layer, word.Name) = (2, "health " + b.Name);
            bool placed = false;
            for (int k = 0; k < states.Count; k++)
            {
                if (states[k].Health[i] is not { } now || k > 0 && states[k - 1].Health[i] == now) continue;
                double from = k == 0 ? 0 : at[k - 1], dotX = box.X + card.Health(now.Word).Dot, wordX = box.X + card.Health(now.Word).Word + wide / 2;
                int gone = Enumerable.Range(k + 1, states.Count - k - 1).FirstOrDefault(j => states[j].Health[i] != now, -1);
                var sign = sheet.Icon(dotX, y, 15, now.Icon, "on-" + now.Ink).On(box);
                sign.Layer = 3;
                // All is well quietly; anything else is said in full ink.
                string ink = now.State == "up" ? "soft" : "ink";
                var (edge, thick) = EdgeOf(now);
                if (!placed) { (dot.X, word.X) = (dotX, wordX); placed = true; }
                else if (card.Over) { dot.Move(from, x: dotX, seconds: 0.2); word.Move(from, x: wordX, seconds: 0.2); }
                if (k == 0) { (dot.Fill, word.Text, word.Ink) = (now.Ink, now.Word, ink); (box.Edge, box.Thick) = (edge, thick); }
                else
                {
                    dot.Paint(from, fill: now.Ink);
                    word.Say(from, now.Word).Paint(from, ink: ink);
                    box.Paint(from, edge: edge, thick: thick).Pulse(from, 1.05);
                    sign.Show(from, "pop", 0.3);
                    sounds.Add((from, now.State switch { "down" => "hit", "up" => "ding", _ => "tick" }));
                }
                if (gone > 0) sign.Hide(at[gone - 1], 0.15);
            }
        }
        // Copies: as boxes behind it, and a number.
        if (states.All(s => s.Copies[i] <= 1)) return;
        foreach (int behind in new[] { 1, 2 })
        {
            var copy = sheet.Box(box.X + behind * 9, box.Y - behind * 9, card.W, card.H, "", "panel", "line").On(box);
            (copy.Corner, copy.Layer, copy.Name) = (14, 1 - behind, "");
            copy.Opacity = states[0].Copies[i] > behind ? 1 : 0;
            for (int k = 1; k < states.Count; k++) if (states[k].Copies[i] > behind != states[k - 1].Copies[i] > behind) copy.Fade(at[k - 1], states[k].Copies[i] > behind ? 1 : 0);
        }
        string Many(int c) => "×" + c.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var count = sheet.Box(box.X + card.W / 2 - 10, box.Y - card.H / 2 - 8, 62, 38, Many(states[0].Copies[i]), "accent", "none", "on-accent", 24).On(box);
        (count.Shape, count.Font, count.Layer, count.Pad, count.Name) = ("pill", "bold", 4, 4, "copies " + b.Name);
        count.Opacity = states[0].Copies[i] > 1 ? 1 : 0;
        for (int k = 1; k < states.Count; k++)
        {
            if (states[k].Copies[i] == states[k - 1].Copies[i]) continue;
            count.Fade(at[k - 1], states[k].Copies[i] > 1 ? 1 : 0, 0.2).Say(at[k - 1], Many(states[k].Copies[i])).Pulse(at[k - 1], 1.25);
            sounds.Add((at[k - 1], states[k].Copies[i] > states[k - 1].Copies[i] ? "pop" : "tick"));
        }
    }

    /// <summary>What each box costs, a line each, and the sum under them.</summary>
    private static void Costs(FigureSheet sheet, Services v, ServiceNet net, IReadOnlyList<ServiceState> states, double[] at, DiagramBox place, NumberStyle style)
    {
        var panel = sheet.Area(place.X, place.Y, place.W, place.H, "", "panel", "line");
        (panel.Corner, panel.Name) = (14, "costs");
        int row = 0;
        for (int i = 0; i < net.Boxes.Count; i++)
        {
            if (net.Boxes[i].Cost is not { } one) continue;
            double y = place.Y + 36 + row++ * 44;
            string Name(int copies) => net.Boxes[i].Name + (copies > 1 ? $" ×{copies}" : "");
            var name = sheet.Label(place.X + 22, y, place.W * 0.55, Name(states[0].Copies[i]), 25, "ink", "left").On(panel);
            var cost = sheet.Label(place.Right - 22, y, place.W * 0.4, "", 25, "ink", "right").On(panel);
            (name.Name, cost.Name) = ("cost name " + net.Boxes[i].Name, "cost " + net.Boxes[i].Name);
            cost.Words = Rolling(states.Select(s => s.Copies[i] * one).ToList(), at, amount => Money(v, amount, style));
            if (!states[0].There[i]) (name.Opacity, cost.Opacity) = (0, 0);
            for (int k = 1; k < states.Count; k++)
            {
                if (states[k].Copies[i] != states[k - 1].Copies[i]) name.Say(at[k - 1], Name(states[k].Copies[i]));
                if (states[k].There[i] == states[k - 1].There[i]) continue;
                name.Fade(at[k - 1], states[k].There[i] ? 1 : 0);
                cost.Fade(at[k - 1], states[k].There[i] ? 1 : 0);
            }
        }
        double last = place.Bottom - 34;
        sheet.Line(place.X + 20, last - 28, place.Right - 20, last - 28, "line", 2).On(panel);
        var per = sheet.Label(place.X + 22, last + 2, place.W * 0.45, v.Cost?.Per is { Length: > 0 } each ? char.ToUpperInvariant(each[0]) + each[1..] : "Together", 25, "soft", "left").On(panel);
        per.Name = "per";
        var sum = sheet.Label(place.Right - 22, last + 2, place.W * 0.55, "", 33, "accent", "right", "bold").On(panel);
        sum.Name = "total";
        sum.Words = Rolling(states.Select(s => s.Cost).ToList(), at, amount => Money(v, amount, style));
        for (int k = 1; k < states.Count; k++) if (Math.Abs(states[k].Cost - states[k - 1].Cost) > 1e-9) sum.Pulse(at[k - 1] + 0.1, 1.05);
    }

    /// <summary>A number that rolls from what it was to what it is after each step.</summary>
    internal static Func<double, string> Rolling(IReadOnlyList<double> values, double[] at, Func<double, string> write) => t =>
    {
        int k = 0;
        while (k < at.Length && k + 1 < values.Count && t >= at[k]) k++;
        if (k == 0) return write(values[0]);
        double share = Math.Clamp((t - at[k - 1]) / 0.6, 0, 1);
        return write(share >= 1 ? values[k] : values[k - 1] + (values[k] - values[k - 1]) * share);
    };

    // ------------------------------------------------------------------ one request

    /// <summary>What is said beside a call's bar when it is answered.</summary>
    private static string Took(RequestRun run, int s, NumberStyle numbers)
    {
        var span = run.Spans[s];
        string took = Ms(span.End - span.Start, numbers);
        return span.Fails ? Culprit(run, s) ? $"error after {took}" : $"error, {took}" : span.Works < span.End - span.Start - 1e-9 ? $"{took}, {Ms(span.Works, numbers)} its own" : took;
    }

    /// <summary>The call that fails itself; those that waited for it only pass the error on.</summary>
    private static bool Culprit(RequestRun run, int s) => run.Spans[s].Fails && !run.Spans.Any(x => x.Parent == s && x.Fails);

    /// <summary>The dot that goes from service to service, and a bar for each call below. Returns when the last of it is done.</summary>
    private static double Request(FigureSheet sheet, Services v, ServiceNet net, Figure[] boxes, List<List<Figure>> ways, IReadOnlyList<RequestRun> runs, IReadOnlyList<RequestBeat?> beats, IReadOnlyList<double> rates,
        double[] at, DiagramBox place, bool tall, List<(double, string)> sounds, Func<RequestRun, CallMoment, bool> rides, Func<RequestRun, double, double, double, double> reads, Func<int, double, (string Edge, double Thick)> edge, NumberStyle numbers)
    {
        var clocks = runs.Select(_ => new StoryClock()).ToList();
        var starts = new double[runs.Count];
        var ended = new double?[runs.Count];
        var came = runs.Select(r => new double?[r.Spans.Count]).ToList();
        var left = runs.Select(r => new double?[r.Spans.Count]).ToList();
        void Go(int run, int span, bool answer, double t)
        {
            // Along the line between the caller and the service, or back.
            var spans = runs[run].Spans;
            int to = net.Find(spans[span].Call.To), from = spans[span].Parent >= 0 ? net.Find(spans[spans[span].Parent].Call.To) : net.Find(v.Request!.From);
            if (from < 0 || from == to) return;
            int k = Enumerable.Range(0, net.Links.Count).OrderBy(i => net.Links[i].From == from ? 0 : 1).FirstOrDefault(i => net.Links[i].From == from && net.Links[i].To == to || net.Links[i].From == to && net.Links[i].To == from, -1);
            if (k < 0) return;
            bool back = (net.Links[k].From == from) == answer;
            var way = back ? ways[k].AsEnumerable().Reverse().ToList() : ways[k];
            bool failed = answer && spans[span].Fails;
            var dot = sheet.Box(0, 0, 26, 26, "", failed ? "bad" : "accent", "back");
            (dot.Shape, dot.Layer, dot.Thick, dot.Name) = ("circle", 6, 3, answer ? "answer" : "call");
            if (failed) (dot.Icon, dot.IconAt, dot.IconSize, dot.Ink) = ("cross", "only", 16, "on-bad");
            var length = way.Select(w => { var p = w.Points(0); double s = 0; for (int j = 1; j < p.Count; j++) s += Math.Sqrt(Math.Pow(p[j].X - p[j - 1].X, 2) + Math.Pow(p[j].Y - p[j - 1].Y, 2)); return Math.Max(1, s); }).ToList();
            double all = length.Sum(), seconds = Ride - 0.06, now = t;
            for (int j = 0; j < way.Count; j++) { double one = seconds * length[j] / all; dot.Ride(way[j], now, one, back, way.Count == 1 ? null : Ease.Line); now += one; }
            dot.Show(t, "none").Hide(t + Ride - 0.04, 0.05);
        }
        for (int k = 0; k < beats.Count; k++)
        {
            if (beats[k] is not { } b) continue;
            var run = runs[b.Run];
            double t = at[k] + 0.3, now = b.From == 0 ? 0 : run.Moments[b.From - 1].At;
            if (b.From == 0) starts[b.Run] = at[k];
            for (int m = b.From; m < b.To; m++)
            {
                var moment = run.Moments[m];
                double seconds = reads(run, rates[b.Run], now, moment.At);
                if (seconds > 0) clocks[b.Run].Add(t, seconds, now, moment.At);
                (t, now) = (t + seconds, moment.At);
                foreach (int i in moment.Answers) { left[b.Run][i] = t; Go(b.Run, i, true, t); if (Culprit(run, i)) sounds.Add((t, "hit")); }
                foreach (int i in moment.Calls) Go(b.Run, i, false, t);
                if (rides(run, moment)) { sounds.Add((t, "swish")); t += Ride; }
                foreach (int i in moment.Calls) came[b.Run][i] = t;
            }
            if (b.To == run.Moments.Count) ended[b.Run] = t;
        }
        // The service a request is at has a lit edge, until it has answered.
        for (int i = 0; i < boxes.Length; i++)
        {
            var visits = Enumerable.Range(0, runs.Count).SelectMany(r => Enumerable.Range(0, runs[r].Spans.Count).Where(s => net.Find(runs[r].Spans[s].Call.To) == i && came[r][s] is not null).Select(s => (Run: r, Span: s, From: came[r][s]!.Value, To: left[r][s]))).ToList();
            foreach (var (r, s, from, to) in visits)
            {
                boxes[i].Paint(from, edge: Culprit(runs[r], s) ? "bad" : "accent", thick: 4.5, seconds: 0.2);
                if (to is not { } t || visits.Any(o => o.Run == r && o.Span != s && o.From <= t && (o.To ?? double.PositiveInfinity) > t)) continue;
                var (after, thick) = edge(i, t);
                boxes[i].Paint(t, edge: after, thick: thick, seconds: 0.25);
            }
        }

        // The bars.
        double most = runs.Max(r => r.Total), names = tall ? 212 : 270, last = 0;
        double longest = runs.SelectMany(r => Enumerable.Range(0, r.Spans.Count).Where(s => r.Spans[s].Made && r.Spans[s].End > r.Total * 0.7).Select(s => FigureKit.WidthOf(Took(r, s, numbers), 23))).DefaultIfEmpty(0).Max();
        double after0 = Math.Max(150, longest * 1.03 + 34), x0 = place.X + names, x1 = place.Right - after0, top = place.Y + 58;
        double X(double ms) => x0 + ms / most * (x1 - x0);
        var frame = sheet.Area(place.X, place.Y, place.W, place.H, "", "panel", "line");
        (frame.Corner, frame.Name) = (14, "spans");
        var (_, high, step) = Charts.Axis(0, most, true, tall ? 4 : 6);
        for (double ms = 0; ms <= Math.Min(high, most) + 1e-9; ms += step)
        {
            sheet.Line(X(ms), top - 8, X(ms), top + runs[0].Spans.Count * BarRow, "line", 1.5).On(frame).Opacity = 0.6;
            sheet.Label(X(ms), place.Y + 28, 120, Ms(ms, numbers), 21, "soft").On(frame);
        }
        if (v.Request!.Text is { Length: > 0 } asked) sheet.Label(place.X + 20, place.Y + 28, names - 60, asked, 21, "ink", "left", "code").On(frame);
        // What the two kinds of bar say.
        double lx = place.X + 20, ly = place.Bottom - 30;
        foreach (var (words, own) in new[] { ("works", true), ("waits", false) })
        {
            var sample = sheet.Box(lx + 17, ly, 34, own ? 20 : 12, "", "info", "none").On(frame);
            (sample.Corner, sample.Opacity) = (own ? 4 : 0, own ? 1 : 0.38);
            sheet.Label(lx + 44, ly, 70, words, 21, "soft", "left").On(frame);
            lx += 124;
        }
        int Current(double t) { int r = 0; while (r + 1 < runs.Count && t >= starts[r + 1]) r++; return r; }
        for (int r = 0; r < runs.Count; r++)
        {
            var run = runs[r];
            double? gone = r + 1 < runs.Count ? starts[r + 1] : null;
            for (int s = 0; s < run.Spans.Count; s++)
            {
                var span = run.Spans[s];
                if (came[r][s] is not { } from) continue;
                double y = top + (s + 0.5) * BarRow, inset = Math.Min(5, span.Depth) * 20;
                var name = sheet.Label(place.X + 20 + inset, y, names - 30 - inset, span.Call.To, 25, "ink", "left", "semibold").On(frame);
                (name.Layer, name.Name) = (2, $"call {s + 1}");
                name.Show(from - 0.2, "fade", 0.3);
                if (gone is { } g) name.Hide(g, 0.2);
                // Between its own work it waits: a paler piece.
                var pieces = new List<(double From, double To, bool Own)>();
                double done = span.Start;
                foreach (var (a, b) in span.Own) { if (a > done + 1e-9) pieces.Add((done, a, false)); pieces.Add((a, b, true)); done = b; }
                if (span.End > done + 1e-9) pieces.Add((done, span.End, false));
                foreach (var (a, b, own) in pieces)
                {
                    double w = X(b) - X(a);
                    var moves = clocks[r].Between(a, b).ToList();
                    if (w < 0.5 || moves.Count == 0) continue;
                    var hold = sheet.Area(X(a), y - (own ? 14 : 7), w, own ? 28 : 14, "", "none", "none").On(frame);
                    (hold.Corner, hold.Clips, hold.Layer) = (own ? Math.Min(4, w / 3) : 0, true, 1);
                    var bar = sheet.Box(X(a) - w / 2, y, w, own ? 28 : 14, "", Culprit(run, s) && own ? "bad" : "info", "none").On(hold);
                    (bar.Corner, bar.Opacity, bar.Name) = (0, own ? 1 : 0.38, own ? $"works {s + 1}" : $"waits {s + 1}");
                    bar.Show(moves[0].At, "none");
                    foreach (var (t, seconds, share) in moves) bar.Move(t, x: X(a) - w / 2 + w * share, seconds: seconds, ease: Ease.Line);
                    if (gone is { } g2) hold.Hide(g2, 0.2);
                    if (own && ended[r] is { } finished && !run.Fails && Same(run.Slowest.Name, span.Call.To)) bar.Paint(finished + 0.2, fill: "accent");
                }
                if (left[r][s] is not { } answered) continue;
                var time = sheet.Label(X(span.End) + 12, y, place.Right - 12 - X(span.End) - 12, Took(run, s, numbers), 23, "ink", "left").On(frame);
                (time.Layer, time.Name) = (2, $"time {s + 1}");
                time.Show(answered, "fade", 0.25);
                if (gone is { } g3) time.Hide(g3, 0.2);
            }
            if (ended[r] is not { } end) { last = Math.Max(last, at[^1] + 0.5); continue; }
            string told = run.Fails ? $"The request fails after {Ms(run.Total, numbers)}" : $"{run.Slowest.Name} takes the most time: {Ms(run.Slowest.Works, numbers)} of {Ms(run.Total, numbers)}";
            double wide = Math.Min(place.Right - 50 - lx, FigureKit.WidthOf(told, 26)), first = Math.Clamp(place.CX - wide / 2, lx + 34, Math.Max(lx + 34, place.Right - 16 - wide));
            var sum = sheet.Label(first, ly, place.Right - 12 - first, told, 26, "ink", "left", "semibold").On(frame);
            var sign = sheet.Icon(first - 24, ly, 28, run.Fails ? "cross" : "clock", run.Fails ? "bad" : "accent").On(sum);
            (sum.Name, sign.Name) = ($"slowest {r + 1}", "");
            sum.Show(end + 0.3, "fade", 0.3);
            if (gone is { } g4) sum.Hide(g4, 0.2);
            sounds.Add((end + 0.3, run.Fails ? "hit" : "ding"));
            last = Math.Max(last, end + 0.8);
        }
        var clock = sheet.Label(place.Right - 18, place.Y + 28, after0 - 40, "", 27, "ink", "right", "semibold").On(frame);
        (clock.Layer, clock.Name) = (2, "clock");
        clock.Words = t => Ms(clocks[Current(t)].At(t), numbers);
        return last;
    }
}
