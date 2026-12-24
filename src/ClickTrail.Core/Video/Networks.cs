using System.Text.Json.Serialization;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>A network scene: a message on its way through computers, the layers it is wrapped in, web requests and answers, connections, names looked up, packets lost and sent again.</summary>
    public Network? Network { get; set; }
}

public sealed class Network
{
    /// <summary>The computers and devices. Those that only stand in "links" are added.</summary>
    public List<NetPlace> Places { get; set; } = new();
    /// <summary>Who is joined to whom and how long the way takes, one a line: "Laptop - Router: 2 ms".</summary>
    [JsonConverter(typeof(NetworkLinksConverter))] public List<string> Links { get; set; } = new();
    /// <summary>A message that goes from one to another along the fastest way.</summary>
    public NetMessage? Message { get; set; }
    /// <summary>The message is shown as the layers wrap it on the way down and unwrap it on the way up.</summary>
    public bool Layers { get; set; }
    /// <summary>Web requests and their answers, shown as cards one after another.</summary>
    public List<WebExchange> Requests { get; set; } = new();
    /// <summary>A connection opened and used: its round trips, or several requests done in different ways.</summary>
    public NetConnection? Connection { get; set; }
    /// <summary>A name looked up: who is asked, and what is kept for next time.</summary>
    public NetLookup? Lookup { get; set; }
    /// <summary>Packets of which some are lost and sent again.</summary>
    public NetLost? Lost { get; set; }
    public List<NetStep> Steps { get; set; } = new();
}

public sealed class NetPlace
{
    public string Name { get; set; } = "";
    /// <summary>laptop, computer, phone, server, database, router, firewall, switch, wifi or cloud; chosen by its name without it.</summary>
    public string? Kind { get; set; }
    /// <summary>Its network address: "192.168.1.10".</summary>
    public string? Address { get; set; }
}

public sealed class NetMessage
{
    public string? From { get; set; }
    public string? To { get; set; }
    /// <summary>What it says: "GET /basket".</summary>
    public string Text { get; set; } = "";
    /// <summary>How many bytes of the program's own data it carries; as many as its text has without it.</summary>
    public int? Bytes { get; set; }
    /// <summary>"tcp" or "udp".</summary>
    public string Over { get; set; } = "tcp";
    /// <summary>The data is encrypted, which is one more layer.</summary>
    public bool Secure { get; set; }
    /// <summary>The port it goes to; 443, 80 or 53 without it.</summary>
    public int? Port { get; set; }
    /// <summary>How many routers it may pass before it is thrown away.</summary>
    public int Hops { get; set; } = 64;
    /// <summary>The way it goes, place by place, when that is not the fastest one.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string>? Path { get; set; }
    /// <summary>What comes back along the same way.</summary>
    public NetAnswer? Answer { get; set; }
}

public sealed class NetAnswer
{
    public string Text { get; set; } = "";
    public int? Bytes { get; set; }
    /// <summary>How long the receiver works before it answers, in milliseconds.</summary>
    public double Work { get; set; }
}

/// <summary>A web request and what comes back.</summary>
public sealed class WebExchange
{
    /// <summary>The method and the address: "GET /basket/42".</summary>
    public string Request { get; set; } = "";
    [JsonConverter(typeof(TextMapConverter))] public Dictionary<string, string>? Headers { get; set; }
    [JsonConverter(typeof(LinesConverter))] public List<string>? Body { get; set; }
    /// <summary>What the server answers; nothing comes back without it.</summary>
    public WebAnswer? Answer { get; set; }
}

public sealed class WebAnswer
{
    public int Status { get; set; } = 200;
    [JsonConverter(typeof(TextMapConverter))] public Dictionary<string, string>? Headers { get; set; }
    [JsonConverter(typeof(LinesConverter))] public List<string>? Body { get; set; }
}

public sealed class NetConnection
{
    public string? From { get; set; }
    public string? To { get; set; }
    /// <summary>How long a message is on its way in one direction, in milliseconds; worked out from "links" without it.</summary>
    public double? Delay { get; set; }
    /// <summary>true: made secure with one more round trip; "old": with two; false: not secure.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Secure { get; set; }
    /// <summary>What is asked for, and how long the server works on it: "GET /page: 50".</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string> Requests { get; set; } = new();
    /// <summary>Ways to compare: "new" (a connection for each), "kept" (one connection, one after another), "together" (one connection, all at once).</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string>? Ways { get; set; }
}

public sealed class NetLookup
{
    /// <summary>The name that is looked up: "www.shop.example".</summary>
    public string Name { get; set; } = "";
    /// <summary>The address it has.</summary>
    public string Address { get; set; } = "";
    /// <summary>For how many seconds the answer may be kept.</summary>
    public double Keep { get; set; } = 300;
    /// <summary>How far the others are from the provider's name server.</summary>
    public NetLookupDelays Delays { get; set; } = new();
    /// <summary>Who asks, and when; one question from a laptop without it.</summary>
    public List<NetAsk> Asks { get; set; } = new();
}

/// <summary>One-way delays from the provider's name server, in milliseconds.</summary>
public sealed class NetLookupDelays
{
    /// <summary>To the one who asks.</summary>
    public double Near { get; set; } = 5;
    public double Root { get; set; } = 15;
    /// <summary>To the server that knows the ending (".example").</summary>
    public double Ending { get; set; } = 20;
    /// <summary>To the name's own server.</summary>
    public double Own { get; set; } = 40;
}

public sealed class NetAsk
{
    public string By { get; set; } = "Laptop";
    /// <summary>How many seconds after the first question.</summary>
    public double After { get; set; }
    /// <summary>Another name, with its address.</summary>
    public string? Name { get; set; }
    public string? Address { get; set; }
}

public sealed class NetLost
{
    public string? From { get; set; }
    public string? To { get; set; }
    /// <summary>How long a packet is on its way in one direction, in milliseconds; worked out from "links" without it.</summary>
    public double? Delay { get; set; }
    public int Packets { get; set; } = 3;
    /// <summary>What is lost: a packet's number, or "answer 2"; written twice, it is lost twice.</summary>
    [JsonConverter(typeof(TextListConverter))] public List<string> Lose { get; set; } = new();
    /// <summary>How long the sender waits for an answer before it sends a packet again; twice a round trip without it.</summary>
    public double? Timeout { get; set; }
    /// <summary>How many packets may be on their way without an answer.</summary>
    public int Window { get; set; } = 1;
    /// <summary>The time between two packets sent one right after the other.</summary>
    public double Gap { get; set; } = 10;
}

/// <summary>One thing that happens.</summary>
public sealed class NetStep
{
    public Moment? At { get; set; }
    /// <summary>What goes on until here: a place, a layer, a part of the connection, a way, a question; "all": to the end.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Run { get; set; }
    /// <summary>true: the message is opened, so that its headers are seen; false: closed.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Open { get; set; }
    public string? Note { get; set; }
}

/// <summary>Network scenes: messages between computers, with the way, the sizes, the times and what is lost worked out.</summary>
public sealed partial class NetworkFamily : SceneFamily<Network>
{
    public override SceneKind Kind => SceneKind.Network;
    public override string Summary => N("computers and what goes between them: a message on its way with its headers opened, its layers, web requests and answers, connections, a name looked up, lost packets");
    public override string Example => """{ "links": ["Laptop - Router: 2", "Router - Server: 20"], "message": { "from": "Laptop", "to": "Server", "text": "GET /basket" }, "steps": [{ "open": true }, { "run": "all" }] }""";
    public override string Guide => """
        network { … } shows one of six things. Ways, times, sizes and what is lost are worked out; you give what they start from. Delays are milliseconds one way.
        1. A message on its way: network { links ["Laptop - Router: 2", "Router - Server: 20"], message { from: "Laptop", to: "Server", text: "GET /basket", bytes: 300, over: "tcp" (or "udp"),
        secure: true, hops: 64, path ["Laptop", …] (else the fastest way), answer { text: "200 OK", bytes: 900, work: 30 } }, steps [{ open: true }, { run: "Router" }, { run: "all" }] }.
        places [{ name, kind, address }] only when a kind (laptop, computer, phone, server, database, router, firewall, switch, wifi, cloud) or an address is to be given.
        Opened, its headers are nested boxes with their real sizes; at each router the link addresses are new and the hop count is one less.
        2. Its layers: the same with layers: true. It is wrapped on the way down and unwrapped on the way up; { run: "network" } goes on to that layer (application, encryption, transport,
        network, link, wire). One router or switch may lie between.
        3. Web requests: network { requests [{ request: "GET /basket/42", headers { "Accept": "application/json" }, body, answer { status: 200, headers, body: "{ … }" } }] },
        steps [{ run: "ask" }, { run: "answer" }]; without "run" a step shows the next request with its answer. The meaning of a status is known.
        4. A connection: network { connection { delay: 40, secure: true, requests ["GET /page: 50"] } }: its round trips on a ladder; { run: "open" }, "secure", "ask".
        With ways ["new", "kept", "together"] and several requests the ways are compared on one time line; { run: "kept" }.
        5. A name: network { lookup { name: "www.shop.example", address: "203.0.113.5", keep: 300 (seconds), asks [{ by: "Laptop" }, { by: "Laptop", after: 60 }] } }; { run: 1 } is the first question.
        6. Lost packets: network { lost { delay: 40, packets: 4, lose [2, "answer 3"], timeout: 200, window: 1 } }; { run: 2 } goes on until packet 2 is answered.
        """;

    protected override Network? In(Scene s) => s.Network;

    protected override IEnumerable<string?> Words(Network n) =>
        n.Steps.Select(s => s.Note).Concat(NetworkRoutes.Read(n).Places.Select(p => p.Name)).Append(n.Connection?.From).Append(n.Connection?.To).Append(n.Lost?.From).Append(n.Lost?.To)
            .Concat(n.Lookup?.Asks.Select(a => a.By) ?? Array.Empty<string?>());

    internal static bool Same(string? a, string? b) => a is not null && b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    internal static bool All(string? text) => Same(text, "all") || Same(text, "true");
    internal static bool No(string? text) => Same(text, "false") || Same(text, "no");
    private static string Quoted(IEnumerable<string> names) => string.Join(", ", names.Select(n => $"\"{n}\""));

    protected override IEnumerable<string> Problems(Network n, Scene s)
    {
        int views = new[] { n.Message is not null, n.Requests.Count > 0, n.Connection is not null, n.Lookup is not null, n.Lost is not null }.Count(x => x);
        if (views != 1)
        {
            yield return views == 0
                ? "\"network\": it needs a \"message\" with \"links\", \"requests\", a \"connection\", a \"lookup\" or \"lost\"."
                : "\"network\": it shows one thing at a time (\"message\", \"requests\", \"connection\", \"lookup\" or \"lost\"): use a scene for each.";
            yield break;
        }
        if (n.Layers && n.Message is null) yield return "\"network\": \"layers\" goes with a \"message\".";
        if (n.Places.Count + n.Links.Count > 0 && (n.Requests.Count > 0 || n.Lookup is not null)) yield return "\"network\": \"places\" and \"links\" do not go with " + (n.Lookup is null ? "\"requests\"." : "\"lookup\".");
        for (int k = 0; k < n.Steps.Count; k++)
        {
            var step = n.Steps[k];
            if (step.Open is not null && (n.Message is null || n.Layers)) yield return $"\"network\": step {k + 1}: \"open\" goes with a \"message\" on its way.";
            else if (step.Open is { } open && !All(open) && !No(open)) yield return $"\"network\": step {k + 1}: \"open\" is true or false.";
            if (step.Run is null && step.Open is null && step.Note is null && n.Requests.Count == 0) yield return $"\"network\": step {k + 1} says nothing: give it \"run\"{(n.Message is null || n.Layers ? "" : ", \"open\"")} or a \"note\".";
        }
        var found = n.Message is not null ? n.Layers ? LayerProblems(n) : PathProblems(n)
            : n.Requests.Count > 0 ? RequestProblems(n) : n.Connection is not null ? ConnectionProblems(n) : n.Lookup is not null ? LookupProblems(n) : LostProblems(n);
        foreach (var problem in found) yield return "\"network\": " + problem;
    }

    protected override ScenePlan Plan(Network n, Scene s, PlanInput input) =>
        n.Message is not null ? n.Layers ? PlanLayers(n, input) : PlanPath(n, input)
        : n.Requests.Count > 0 ? PlanRequests(n, input) : n.Connection is not null ? PlanConnection(n, input) : n.Lookup is not null ? PlanLookup(n, input) : PlanLost(n, input);

    protected override string? Describe(Network n, Scene s) =>
        n.Message is not null ? n.Layers ? DescribeLayers(n) : DescribePath(n)
        : n.Requests.Count > 0 ? DescribeRequests(n) : n.Connection is not null ? DescribeConnection(n) : n.Lookup is not null ? DescribeLookup(n) : n.Lost is not null ? DescribeLost(n) : null;

    // ------------------------------------------------------------------ small things all views use

    /// <summary>"2 ms", "12.5 ms", "1,250 ms".</summary>
    internal static string Ms(double value, NumberStyle numbers) => numbers.Write(value, Math.Abs(value - Math.Round(value)) < 0.05 ? 0 : 1) + " ms";
    internal static string Bytes(int value, NumberStyle numbers) => numbers.Write(value, 0) + (value == 1 ? " byte" : " bytes");
    internal static string Percent(double share, NumberStyle numbers) => numbers.Write(share * 100, share is > 0.995 and < 1 ? 1 : 0) + " %";

    /// <summary>The size at which a text fits on one line, never more than asked for.</summary>
    private static double Fit(string text, double size, double room, bool code = false) => Math.Min(size, room / Math.Max(1, FigureKit.WidthOf(text, 1, code)));

    /// <summary>"Router", "Router and Provider", "Router, Provider and Exchange".</summary>
    private static string Listed(IReadOnlyList<string> names) => names.Count switch { 0 => "", 1 => names[0], _ => string.Join(", ", names.SkipLast(1)) + " and " + names[^1] };

    /// <param name="much">There is a lot to show: on an upright picture everything gets a little smaller.</param>
    private static FigureSheet Sheet(PlanInput input, bool much = false) => input.Tall ? much ? new FigureSheet(950, 1130) : new FigureSheet(880, 1046) : new FigureSheet(1480, 760);
    private static bool Noted(Network n) => n.Steps.Any(s => s.Note is not null);

    /// <summary>A few words at the bottom of the sheet that change with the steps.</summary>
    private static void Notes(FigureSheet sheet, Network n, double[] at)
    {
        if (!Noted(n)) return;
        var words = sheet.Label(sheet.Width / 2, sheet.Height - 44, sheet.Width - 60, "", 29, "soft", "center", "regular", 2);
        words.Name = "note";
        for (int k = 0; k < n.Steps.Count && k < at.Length; k++) if (n.Steps[k].Note is { } text) words.Say(at[k], text);
    }

    /// <summary>A point nothing is seen of, for a line to start or end at.</summary>
    private static Figure Point(FigureSheet sheet, double x, double y) { var p = sheet.Box(x, y, 1, 1, "", "none", "none"); p.Shape = "none"; return p; }

    /// <summary>A clock that counts while things go on: known times on the video's time, and between them it runs.</summary>
    private static Func<double, string> Counts(IReadOnlyList<(double T, double Ms)> known, NumberStyle numbers) => t =>
    {
        if (known.Count == 0 || t <= known[0].T) return Ms(known.Count == 0 ? 0 : known[0].Ms, numbers);
        for (int i = 1; i < known.Count; i++)
            if (t < known[i].T)
            {
                double value = known[i - 1].Ms + (known[i].Ms - known[i - 1].Ms) * (t - known[i - 1].T) / Math.Max(1e-9, known[i].T - known[i - 1].T);
                return Ms(Math.Round(value), numbers);
            }
        return Ms(known[^1].Ms, numbers);
    };

    private const string RouterPicture = "M12,3 V9 M9.5,5.5 L12,3 L14.5,5.5 M12,21 V15 M9.5,18.5 L12,21 L14.5,18.5 M9,12 H3 M5.5,9.5 L3,12 L5.5,14.5 M15,12 H21 M18.5,9.5 L21,12 L18.5,14.5";
    private const string SwitchPicture = "M3,8 H20 M16.5,4.5 L20,8 L16.5,11.5 M21,16 H4 M7.5,12.5 L4,16 L7.5,19.5";

    /// <summary>The picture of a computer or device on its own.</summary>
    private static Figure Picture(FigureSheet sheet, NetLook look, double x, double y, double side, string ink = "accent") => look.Id switch
    {
        "router" => sheet.Path(x, y, side, side, RouterPicture, 24, 24, ink, "none", side / 13),
        "switch" => sheet.Path(x, y, side, side, SwitchPicture, 24, 24, ink, "none", side / 13),
        _ => sheet.Icon(x, y, side, look.Icon, ink),
    };

    /// <summary>A computer or device: a card with its picture, and its name and address under it.</summary>
    private static Figure Card(FigureSheet sheet, NetPlace p, NetLook look, double x, double y, double side, double room, int lines, string? address)
    {
        var card = sheet.Box(x, y, side, side, "", "panel", "line");
        (card.Shape, card.Corner, card.Shadow, card.Name) = (look.Role == NetRole.Router ? "circle" : "box", 16, true, "place " + p.Name);
        Picture(sheet, look, x, y, side * 0.56).On(card).Layer = 1;
        var name = sheet.Label(x, y + side / 2 + 6 + 17.0 * lines, room, p.Name, 24, "ink", "center", "semibold", lines).On(card);
        name.Name = "name " + p.Name;
        if (address is not null) sheet.Label(x, y + side / 2 + 8 + 34 * lines + 14, room, address, Math.Min(21, Fit(address, 21, room - 4, true)), "soft", "center", "code").On(card).Name = "address " + p.Name;
        return card;
    }

    /// <summary>A small word on a light ground: "new", "-1".</summary>
    private static Figure Tag(FigureSheet sheet, double x, double y, string text, string colour = "accent")
    {
        var tag = sheet.Box(x, y, FigureKit.WidthOf(text, 20) + 26, 32, text, colour, "none", "on-" + colour, 20);
        (tag.Shape, tag.Pad, tag.Layer, tag.Font) = ("pill", 1, 4, "semibold");
        return tag;
    }
}
