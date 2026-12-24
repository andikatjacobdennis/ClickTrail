using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Network scenes: the way a message takes, what its headers say and how big they are, what connections and lookups cost in time, and what happens when packets are lost.</summary>
public sealed class NetworkSceneTests
{
    private static string Scene(string part, string narration = "", string extra = "") =>
        $$"""{ "kind": "network", "title": "On the wire", "narration": "{{(narration.Length > 0 ? narration : "This is how computers talk to each other. First we look at what is sent. Then it goes on its way through the network. At the end we see what it came to.")}}"{{extra}}, "network": {{part}} }""";
    private static Network Of(string part) => VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{Scene(part)}} ] }""").Scenes[0].Network!;

    // ------------------------------------------------------------------ the way

    private static string Way(string from, string to, params string[] links)
    {
        var map = NetworkRoutes.Read(new Network { Links = links.ToList() });
        Assert.Empty(map.Problems);
        return map.Way(map.Find(from), map.Find(to)) is { } way ? string.Join(" ", way.Select(i => map.Places[i].Name)) + FormattableString.Invariant($" {map.Delay(way):0.##}") : "none";
    }

    [Fact]
    public void A_message_takes_the_way_with_the_least_delay()
    {
        // 10 + 20 against 5 + 30.
        Assert.Equal("A B D 30", Way("A", "D", "A - B: 10", "B - D: 20", "A - C: 5", "C - D: 30"));
        Assert.Equal("D C A 26", Way("D", "A", "A - B: 10", "B - D: 20", "A - C: 5", "C - D: 21"));
        // More links, but faster: 1 + 1 + 1 against 10.
        Assert.Equal("A B C D 3", Way("A", "D", "A - D: 10", "A - B - C - D: 1"));
        // As fast: the one with fewer links.
        Assert.Equal("A D 20", Way("A", "D", "A - B: 10", "B - D: 10", "A - D: 20"));
        Assert.Equal("none", Way("A", "D", "A - B: 10", "C - D: 10"));
        // Written in other ways, with other units.
        Assert.Equal("A B C 1010.5", Way("A", "C", "A -> B: 10.5 ms", "B <-> C: 1 s"));
    }

    [Theory]
    [InlineData("""["A - B: 10", "B - C: 2.5"]""", "A - B: 10|B - C: 2.5")]
    [InlineData("\"A - B: 10\"", "A - B: 10")]
    [InlineData("""[{ "from": "A", "to": "B", "delay": 10 }, { "from": "B", "to": "C" }]""", "A - B: 10|B - C")]
    public void Links_may_have_their_parts_named(string links, string read) =>
        Assert.Equal(read, string.Join("|", Of($$"""{ "links": {{links}}, "message": { "from": "A", "to": "B" } }""").Links));

    [Fact]
    public void Phones_and_laptops_do_not_pass_messages_on_when_a_router_can()
    {
        Assert.Equal("Laptop Router Server 20", Way("Laptop", "Server", "Laptop - Phone: 1", "Phone - Server: 1", "Laptop - Router: 10", "Router - Server: 10"));
        Assert.Equal("Laptop Phone Server 2", Way("Laptop", "Server", "Laptop - Phone: 1", "Phone - Server: 1"));
    }

    private const string Home = """
        "places": [ { "name": "Laptop", "address": "192.168.1.10" }, { "name": "Shop server", "address": "203.0.113.5" } ],
        "links": ["Laptop - Switch: 1", "Switch - Home router: 1", "Home router - Provider: 8", "Provider - Shop server: 20"]
        """;

    /// <summary>"Laptop 0: Laptop to Home router, 192.168.1.10 to 203.0.113.5, 64" for every stop.</summary>
    private static string[] Stops(string part)
    {
        var n = Of(part);
        var map = NetworkRoutes.Read(n);
        return NetworkRoutes.Follow(map, n.Message!, NetworkRoutes.WayOf(map, n.Message!)!).Stops.Select(s => FormattableString.Invariant(
            $"{map.Places[s.Place].Name} {s.At:0.##}: {map.Places[s.Header.LinkFrom].Name} to {map.Places[s.Header.LinkTo].Name}, {s.Header.From}:{s.Header.FromPort} to {s.Header.To}:{s.Header.ToPort}, {s.Header.Hops}{(s.NewLink ? " new" : "")}{(s.NewAddress ? " address" : "")}{(s.Dropped ? " gone" : "")}")).ToArray();
    }

    [Fact]
    public void Routers_put_new_link_addresses_in_and_take_one_from_the_hop_count_and_switches_do_nothing()
    {
        Assert.Equal(new[]
        {
            "Laptop 0: Laptop to Home router, 192.168.1.10:50412 to 203.0.113.5:443, 64",
            "Switch 1: Laptop to Home router, 192.168.1.10:50412 to 203.0.113.5:443, 64",
            // The laptop's address is only good at home: the first router puts its own in.
            "Home router 2: Home router to Provider, 198.51.100.1:50412 to 203.0.113.5:443, 63 new address",
            "Provider 10: Provider to Shop server, 198.51.100.1:50412 to 203.0.113.5:443, 62 new",
            "Shop server 30: Provider to Shop server, 198.51.100.1:50412 to 203.0.113.5:443, 62",
            // The answer starts afresh, and the router knows whom it is for.
            "Shop server 70: Shop server to Provider, 203.0.113.5:443 to 198.51.100.1:50412, 64",
            "Provider 90: Provider to Home router, 203.0.113.5:443 to 198.51.100.1:50412, 63 new",
            "Home router 98: Home router to Laptop, 203.0.113.5:443 to 192.168.1.10:50412, 62 new address",
            "Switch 99: Home router to Laptop, 203.0.113.5:443 to 192.168.1.10:50412, 62",
            "Laptop 100: Home router to Laptop, 203.0.113.5:443 to 192.168.1.10:50412, 62",
        }, Stops($$"""{ {{Home}}, "message": { "from": "Laptop", "to": "Shop server", "text": "GET /", "secure": true, "answer": { "text": "200 OK", "work": 40 } } }"""));
    }

    [Fact]
    public void A_message_whose_hops_are_used_up_is_thrown_away()
    {
        var stops = Stops($$"""{ {{Home}}, "message": { "from": "Laptop", "to": "Shop server", "text": "GET /", "hops": 2, "answer": { "text": "200 OK" } } }""");
        Assert.Equal(4, stops.Length);
        Assert.Equal("Home router 2: Home router to Provider, 198.51.100.1:50412 to 203.0.113.5:80, 1 new address", stops[2]);
        Assert.EndsWith(", 0 gone", stops[3]);
        // Two private ends: nothing is changed on the way.
        Assert.Equal("Router 1: Router to Server, 10.0.1.10:50412 to 10.0.2.20:53, 63 new", Stops("""{ "links": ["Laptop - Router - Server: 1"], "message": { "from": "Laptop", "to": "Server", "text": "hi", "over": "udp" } }""")[1]);
    }

    // ------------------------------------------------------------------ sizes

    private static (int Frames, int First, int Total, int Padding, int Data) Sized(int data, bool udp = false, bool secure = false)
    {
        var s = NetworkSizes.Of(data, udp, secure);
        return (s.Frames, s.First, s.Total, s.Padding, s.FirstData);
    }

    [Fact]
    public void Headers_have_their_real_sizes()
    {
        // 14 + 20 + 20 + 300 + 4.
        Assert.Equal((1, 358, 358, 0, 300), Sized(300));
        Assert.Equal(300 / 358.0, NetworkSizes.Of(300, false, false).Share, 6);
        // 22 more when it is encrypted, and 12 fewer over UDP.
        Assert.Equal((1, 380, 380, 0, 300), Sized(300, secure: true));
        Assert.Equal((1, 346, 346, 0, 300), Sized(300, udp: true));
        // At most 1500 inside a frame: 1460 of data over TCP, 1472 over UDP.
        Assert.Equal((1, 1518, 1518, 0, 1460), Sized(1460));
        Assert.Equal((2, 1518, 1582, 0, 1460), Sized(1461));
        Assert.Equal((1, 1518, 1518, 0, 1472), Sized(1472, udp: true));
        Assert.Equal((2, 1518, 1582, 0, 1472), Sized(1473, udp: true));
        Assert.Equal((1, 1518, 1518, 0, 1438), Sized(1438, secure: true));
        Assert.Equal(2, Sized(1439, secure: true).Frames);
        // 4000 = 1460 + 1460 + 1080: twice 1518, and 1138.
        Assert.Equal((3, 1518, 4174, 0, 1460), Sized(4000));
        // At least 46 inside: 20 + 8 + 5 is filled up with 13; without data 40 with 6.
        Assert.Equal((1, 64, 64, 13, 5), Sized(5, udp: true));
        Assert.Equal((1, 64, 64, 6, 0), Sized(0));
        // As many bytes as the text has, when no number is given: two for the letter with an accent.
        Assert.Equal(5, NetworkSizes.BytesOf("caf\u00e9", null));
    }

    // ------------------------------------------------------------------ connections

    [Fact]
    public void A_connection_costs_round_trips()
    {
        string Parts(string? secure, params (string, double)[] asked) => string.Join(", ", NetworkTrips.Ladder(40, NetworkTrips.SecureTrips(secure), asked).Select(p => FormattableString.Invariant($"{p.Id} {p.From}-{p.To}")));
        Assert.Equal("open 0-80, ask 80-210", Parts(null, ("GET /", 50)));
        Assert.Equal("open 0-80, secure 80-160, ask 160-290", Parts("true", ("GET /", 50)));
        Assert.Equal("open 0-80, secure 80-240, ask 240-370", Parts("old", ("GET /", 50)));
        Assert.Equal("open 0-80, ask 80-210, ask 210-290", Parts("false", ("GET /", 50), ("GET /b", 0)));
        var ask = NetworkTrips.Ladder(40, 0, new[] { ("GET /", 50.0) })[1];
        Assert.Equal((80, 120, 170, 210), (ask.Messages[0].Leaves, ask.Messages[0].Arrives, ask.Messages[1].Leaves, ask.Messages[1].Arrives));
    }

    [Fact]
    public void Several_requests_take_as_long_as_the_way_they_are_done_needs()
    {
        var asked = new[] { ("GET /a", 50.0), ("GET /b", 20.0), ("GET /c", 30.0) };
        // A new connection each: (80 + 80 + 80) three times, and 50 + 20 + 30 of work.
        Assert.Equal(820, NetworkTrips.Way("new", 40, 1, asked).Total);
        // One connection: 160 once, then 130 + 100 + 110.
        Assert.Equal(500, NetworkTrips.Way("kept", 40, 1, asked).Total);
        // All at once: 160, then as long as the longest.
        Assert.Equal(290, NetworkTrips.Way("together", 40, 1, asked).Total);
        Assert.Equal(new[] { (2, "there", 160.0, 200.0), (2, "work", 200.0, 230.0), (2, "back", 230.0, 270.0) }, NetworkTrips.Way("together", 40, 1, asked).Bars.Where(b => b.Request == 2).Select(b => (b.Request, b.Part, b.From, b.To)));
    }

    [Fact]
    public void The_delay_of_a_connection_can_come_from_the_links()
    {
        var plan = FamilyCheck.Plan(Scene("""{ "links": ["Laptop - Router: 5", "Router - Server: 35"], "connection": { "from": "Laptop", "to": "Server", "secure": true, "requests": ["GET /page: 50"] } }"""));
        Assert.Equal(("80 ms", "80 ms", "130 ms", "290 ms"), (FamilyCheck.Says(plan, "sum 1", plan.End), FamilyCheck.Says(plan, "sum 2", plan.End), FamilyCheck.Says(plan, "sum 3", plan.End), FamilyCheck.Says(plan, "clock", plan.End)));
        Assert.Equal("80 + 80 + 130 = 290 ms", FamilyCheck.Says(plan, "all", plan.End));
    }

    // ------------------------------------------------------------------ names

    [Fact]
    public void A_name_is_only_asked_for_as_far_as_nobody_knows_it()
    {
        var story = NetworkLookup.Follow(Of("""
            { "lookup": { "name": "www.shop.example", "address": "203.0.113.5", "keep": 300, "asks": [
              { "by": "Laptop" }, { "by": "Laptop", "after": 60 }, { "by": "Phone", "after": 100 }, { "by": "Laptop", "after": 300 } ] } }
            """).Lookup!);
        string Told(LookupRun r) => FormattableString.Invariant($"{r.By} {r.Ms} ms, {r.Hops.Count} hops, {r.KnownBy}");
        Assert.Equal(new[]
        {
            // 2 x (5 + 15 + 20 + 40).
            "Laptop 160 ms, 8 hops, Server of shop.example", "Laptop 0 ms, 0 hops, Laptop", "Phone 10 ms, 2 hops, Provider's name server",
            // Kept for 300 seconds, so at 300 it is too old; who knows the name's own server is still known: 2 x (5 + 40).
            "Laptop 90 ms, 4 hops, Server of shop.example",
        }, story.Runs.Select(Told));
        // The phone gets what is left of the time, not the whole of it.
        Assert.Equal(300, story.Runs[2].Then.Single(k => k.By == "Phone").Until);
        Assert.Equal(600, story.Runs[3].Then.Single(k => k.By == "Laptop").Until);
        Assert.Equal(new[] { ".example", "shop.example", "www.shop.example" }, story.Runs[0].Then.Where(k => k.By == LookupStory.Resolver).Select(k => k.Name));
        Assert.Equal(new[] { "Laptop", "Phone", "Provider's name server", "Root server", "Server for .example", "Server of shop.example" }, story.Columns);
    }

    [Fact]
    public void Another_name_of_the_same_place_needs_only_the_last_question()
    {
        var story = NetworkLookup.Follow(Of("""
            { "lookup": { "name": "www.shop.example", "address": "203.0.113.5", "asks": [ {}, { "name": "api.shop.example", "address": "203.0.113.9" }, { "name": "www.bank.example", "address": "198.51.100.3" } ] } }
            """).Lookup!);
        Assert.Equal(new[] { 160.0, 90, 130 }, story.Runs.Select(r => r.Ms));
    }

    // ------------------------------------------------------------------ what is lost

    private static string Lost(int packets, int window, double timeout, params string[] lose)
    {
        var run = NetworkLoss.Follow(packets, 40, timeout, window, 10, lose.Select(x => NetworkLoss.Read(x)!.Value));
        return string.Join(", ", run.Packets.Where(p => !p.Answer).Select(p => FormattableString.Invariant($"{p.Number} at {p.Leaves}{(p.Lost ? " lost" : "")}"))) + FormattableString.Invariant($"; {run.Total}");
    }

    [Fact]
    public void What_is_not_answered_in_time_is_sent_again()
    {
        Assert.Equal("1 at 0, 2 at 80, 3 at 160, 4 at 240; 320", Lost(4, 1, 200));
        Assert.Equal("1 at 0, 2 at 80 lost, 2 at 280, 3 at 360, 4 at 440; 520", Lost(4, 1, 200, "2"));
        Assert.Equal("1 at 0, 2 at 80 lost, 2 at 280 lost, 2 at 480, 3 at 560; 640", Lost(3, 1, 200, "2", "2"));
        // Two on their way at once: while the first is missing the third may not go.
        Assert.Equal("1 at 0, 2 at 10, 3 at 80, 4 at 90; 170", Lost(4, 2, 200));
        Assert.Equal("1 at 0 lost, 2 at 10, 1 at 200, 3 at 280, 4 at 290; 370", Lost(4, 2, 200, "1"));
    }

    [Fact]
    public void A_lost_answer_makes_the_packet_come_twice()
    {
        var run = NetworkLoss.Follow(2, 40, 200, 1, 10, new[] { (1, true) });
        Assert.Equal(new[] { (1, false, false), (1, true, false), (1, false, true), (1, true, true), (2, false, false), (2, true, false) }, run.Packets.Select(p => (p.Number, p.Answer, p.Again)));
        Assert.Equal((3, 1, 360.0), (run.Sent, run.Lost, run.Total));
        Assert.Equal(new LostTimer(1, 0, 200), Assert.Single(run.Timers));
        var plan = FamilyCheck.Plan(Scene("""{ "lost": { "delay": 40, "packets": 4, "lose": [2], "timeout": 200 } }"""));
        Assert.Equal(("5", "1", "320 ms", "520 ms"), (FamilyCheck.Says(plan, "sent", plan.End), FamilyCheck.Says(plan, "lost count", plan.End), FamilyCheck.Says(plan, "without", plan.End), FamilyCheck.Says(plan, "clock", plan.End)));
    }

    // ------------------------------------------------------------------ what the pictures say

    [Fact]
    public void The_opened_message_says_what_is_new_at_each_hop()
    {
        var plan = FamilyCheck.Plan(Scene($$"""
            { {{Home}}, "message": { "from": "Laptop", "to": "Shop server", "text": "GET /basket", "bytes": 300 },
              "steps": [ { "open": true }, { "run": "Switch" }, { "run": "Home router" }, { "run": "all" } ] }
            """));
        (string, string, string, string) At(double t) => (FamilyCheck.Says(plan, "clock", t), FamilyCheck.Says(plan, "link to", t), FamilyCheck.Says(plan, "ip from", t), FamilyCheck.Says(plan, "hops left", t));
        Assert.Equal(("0 ms", "to Home router", "from 192.168.1.10", "hops left: 64"), At(plan.Steps[1] - 0.05));
        Assert.Equal(("1 ms", "to Home router", "from 192.168.1.10", "hops left: 64"), At(plan.Steps[2] - 0.05));
        // While it is at the router, the sum is seen.
        Assert.Equal(("2 ms", "to Provider", "from 198.51.100.1", "hops: 64 \u2212 1 = 63"), At(plan.Steps[3] - 0.05));
        Assert.Equal("hops left: 63", FamilyCheck.Says(plan, "hops left", plan.Steps[3] + 0.5));
        Assert.Equal(("30 ms", "to Shop server", "from 198.51.100.1", "hops left: 62"), At(plan.End));
        Assert.Equal(("There after 1 + 1 + 8 + 20 = 30 ms", "358 bytes are sent", "84 % of it is data"), (FamilyCheck.Says(plan, "caption", plan.End), FamilyCheck.Says(plan, "total", plan.End), FamilyCheck.Says(plan, "share", plan.End)));
        Assert.Contains("header link", FamilyCheck.Seen(plan, plan.End));
        // The bar is to scale: 58 of 358 bytes are headers.
        double headers = plan.Find("bar headers")!.At(plan.End).W, data = plan.Find("bar data")!.At(plan.End).W;
        Assert.Equal(58 / 358.0, headers / (headers + data), 2);
    }

    [Fact]
    public void Layers_put_their_headers_on_and_take_them_off()
    {
        var plan = FamilyCheck.Plan(Scene("""{ "links": ["Laptop - Router: 2", "Router - Server: 20"], "message": { "from": "Laptop", "to": "Server", "text": "GET /basket", "bytes": 300 }, "layers": true }"""));
        string Total(int i) => FamilyCheck.Says(plan, $"total {i}", plan.End);
        Assert.Equal(new[] { "300 bytes", "320 bytes", "340 bytes", "358 bytes" }, new[] { Total(1), Total(2), Total(3), Total(4) });
        // The router goes up to the packet and no further; the server up to the data.
        Assert.Equal(new[] { "358 bytes", "340 bytes", "358 bytes" }, new[] { Total(6), Total(7), Total(8) });
        Assert.Equal(new[] { "358 bytes", "340 bytes", "320 bytes", "300 bytes" }, new[] { Total(10), Total(11), Total(12), Total(13) });
        Assert.Equal(("to Router", "not for me, hops left: 63", "to Server"), (FamilyCheck.Says(plan, "says 4", plan.End), FamilyCheck.Says(plan, "says 7", plan.End), FamilyCheck.Says(plan, "says 8", plan.End)));
    }

    [Fact]
    public void A_status_is_known_by_its_number()
    {
        Assert.Equal(("Not Found", "there is nothing at this address", "warn"), (WebStatus.Of(404)!.Name, WebStatus.Of(404)!.Means, WebStatus.Of(404)!.Look.Colour));
        Assert.Equal(new[] { "info", "good", "violet", "warn", "bad" }, new[] { 100, 200, 301, 429, 503 }.Select(c => WebStatus.Of(c)!.Look.Colour));
        Assert.Null(WebStatus.Of(299));
        Assert.All(WebStatus.Codes, c => Assert.InRange(c, 100, 599));
        var plan = FamilyCheck.Plan(Scene("""{ "requests": [ { "request": "GET /basket/42", "answer": { "status": 404 } }, { "request": "POST /orders", "body": "{ \"item\": 7 }", "answer": { "status": 201, "headers": { "Content-Length": "" }, "body": "done" } } ] }"""));
        Assert.Equal(("404", "Not Found", "There is nothing at this address"), (FamilyCheck.Says(plan, "status 1", plan.Steps[1] - 0.4), FamilyCheck.Says(plan, "status name 1", plan.Steps[1] - 0.4), FamilyCheck.Says(plan, "meaning 1", plan.Steps[1] - 0.4)));
        Assert.Equal("4", FamilyCheck.Says(plan, "header answer 2 Content-Length", plan.End));
        Assert.DoesNotContain("answer 1", FamilyCheck.Seen(plan, plan.End));
    }

    [Theory]
    [InlineData("""{ "links": ["Laptop - Router: 2", "Router - Server: 20"], "message": { "from": "Laptop", "to": "Server", "text": "GET /basket", "bytes": 300, "answer": { "text": "200 OK", "work": 6 } } }""",
        "The message \"GET /basket\" goes from Laptop to Server through Router and is there after 22 ms. The answer \"200 OK\" is back after 50 ms. Opened, its headers show how 300 bytes of data become 358 bytes.")]
    [InlineData("""{ "links": ["Laptop - Router: 2", "Router - Server: 20"], "message": { "from": "Laptop", "to": "Server", "text": "GET /basket", "bytes": 300 }, "layers": true }""",
        "Laptop wraps the message \"GET /basket\" on its way down through the layers: 300 bytes become 320 with TCP, 340 with IP and 358 with the frame. Router opens the frame, reads the address and puts a new frame round the packet. Server takes the headers off again on the way up.")]
    [InlineData("""{ "requests": [ { "request": "GET /basket/42", "answer": { "status": 404 } }, { "request": "GET /slow" } ] }""",
        "The request GET /basket/42 is answered with 404 Not Found: there is nothing at this address. The request GET /slow gets no answer.")]
    [InlineData("""{ "connection": { "delay": 40, "requests": ["GET /page: 50"] } }""",
        "A connection with a delay of 40 ms each way. Open the connection: one round trip, 80 ms. Ask and answer: one round trip and 50 ms of work, 130 ms. All in all 210 ms.")]
    [InlineData("""{ "connection": { "delay": 40, "secure": true, "requests": ["GET /page: 50", "GET /style.css: 20", "GET /photo.jpg: 30"], "ways": ["new", "kept", "together"] } }""",
        "3 requests with a delay of 40 ms each way. A new connection for each: 820 ms. One connection, one after another: 500 ms. One connection, all at once: 290 ms.")]
    [InlineData("""{ "lookup": { "name": "www.shop.example", "address": "203.0.113.5", "asks": [ { "by": "Laptop" }, { "by": "Laptop", "after": 60 }, { "by": "Phone", "after": 400 } ] } }""",
        "Laptop looks up www.shop.example: the root server, the server for .example and the server of shop.example are asked for it; 160 ms. 60 seconds later, Laptop looks up www.shop.example: it still has the answer in its own memory. 6.7 minutes later, Phone looks up www.shop.example: the server of shop.example is asked for it; 90 ms.")]
    [InlineData("""{ "lost": { "delay": 40, "packets": 4, "lose": [2], "timeout": 200 } }""",
        "4 packets are sent, each answered when it is there. Packet 2 is lost. When no answer has come for 200 ms, the packet is sent again. All of it takes 520 ms, and 320 ms when nothing is lost.")]
    public void What_is_shown_is_said_for_those_who_cannot_see_it(string part, string says) =>
        Assert.Equal(says, new NetworkFamily().Describe(VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{Scene(part)}} ] }""").Scenes[0]));

    // ------------------------------------------------------------------ what is wrong is said

    [Theory]
    [InlineData("""{ "links": ["A - B: 2"] }""", "it needs a \"message\"")]
    [InlineData("""{ "requests": [ { "request": "GET /" } ], "lost": { "delay": 10 } }""", "one thing at a time")]
    [InlineData("""{ "links": ["Laptop, Server"], "message": { "from": "Laptop", "to": "Server", "text": "hi" } }""", "is written \"Laptop - Router: 2\"")]
    [InlineData("""{ "links": ["Laptop - Server"], "message": { "from": "Laptop", "to": "Server", "text": "hi" } }""", "\"Laptop - Server: 10\"")]
    [InlineData("""{ "links": ["Laptop - Router: 2", "Shop - Server: 3"], "message": { "from": "Laptop", "to": "Server", "text": "hi" } }""", "there is no way from \"Laptop\" to \"Server\"")]
    [InlineData("""{ "links": ["Laptop - Server: 2"], "message": { "from": "Laptop", "to": "Shop", "text": "hi" } }""", "\"to\" is \"Shop\", which is not one of \"Laptop\", \"Server\"")]
    [InlineData("""{ "links": ["Laptop - Server: 2"], "message": { "from": "Laptop", "to": "Server", "text": "hi" }, "steps": [ { "run": "Router" } ] }""", "\"run\" goes on to one of \"Laptop\", \"Server\"")]
    [InlineData("""{ "links": ["Laptop - Server: 2"], "message": { "from": "Laptop", "to": "Server", "text": "hi", "over": "udp", "bytes": 70000 } }""", "at most 65507 bytes")]
    [InlineData("""{ "places": [ { "name": "Laptop", "kind": "labtop" } ], "links": ["Laptop - Server: 2"], "message": { "from": "Laptop", "to": "Server", "text": "hi" } }""", "did you mean \"laptop\"?")]
    [InlineData("""{ "places": [ { "name": "Laptop", "address": "192.168.1.300" } ], "links": ["Laptop - Server: 2"], "message": { "from": "Laptop", "to": "Server", "text": "hi" } }""", "is not an address")]
    [InlineData("""{ "requests": [ { "request": "GET /", "answer": { "status": 299 } } ] }""", "there is no status 299")]
    [InlineData("""{ "requests": [ { "request": "DELETE /orders/7", "answer": { "status": 204, "body": "gone" } } ] }""", "never has a body")]
    [InlineData("""{ "requests": [ { "request": "GTE /" } ] }""", "did you mean \"GET\"?")]
    [InlineData("""{ "requests": [ { "request": "GET /", "answer": { "status": 200, "headers": { "Content-Length": 20 }, "body": "hello" } } ] }""", "says 20, but the body has 5 bytes")]
    [InlineData("""{ "requests": [ { "request": "GET /", "answer": { "status": 200 } } ], "steps": [ { "run": "answer" } ] }""", "has not been sent yet")]
    [InlineData("""{ "connection": { "requests": ["GET /"] } }""", "it needs a \"delay\"")]
    [InlineData("""{ "connection": { "delay": 40, "ways": ["parallel"] } }""", "\"parallel\" is none of them")]
    [InlineData("""{ "lookup": { "name": "shop", "address": "203.0.113.5" } }""", "at least two parts")]
    [InlineData("""{ "lost": { "delay": 40, "lose": [2], "timeout": 60 } }""", "longer than a round trip, 80 ms")]
    [InlineData("""{ "lost": { "delay": 40, "packets": 3, "lose": [5] } }""", "there is no packet 5")]
    public void Mistakes_are_said_in_plain_words(string part, string says) => FamilyCheck.Wrong(Scene(part), says);

    // ------------------------------------------------------------------ every view, as it is drawn

    [Fact]
    public Task Messages_on_their_way_are_drawn_well() => FamilyCheck.AllAsync(new[]
    {
        Scene(new NetworkFamily().Example),
        Scene($$"""{ {{Home}}, "message": { "from": "Laptop", "to": "Shop server", "text": "GET /basket", "bytes": 300, "answer": { "text": "200 OK", "bytes": 900, "work": 30 } }, "steps": [ { "open": true, "note": "The message is opened: every layer has a header of its own." }, { "run": "Home router", "note": "The switch changes nothing; the router puts new link addresses in." }, { "run": "Shop server" }, { "run": "all", "note": "The answer comes back the same way." } ] }"""),
        Scene("""{ "links": ["Laptop - Router A: 2", "Router A - Router B: 10", "Router B - Server: 5", "Router A - Router C: 4", "Router C - Server: 30", "Router C - Router D: 9"], "message": { "from": "Laptop", "to": "Server", "text": "GET /photo", "bytes": 4000 }, "steps": [ { "note": "Two ways lead to the server." }, { "run": "all", "note": "The fastest one is taken." }, { "open": true, "note": "It is too big for one packet." } ] }"""),
        Scene("""{ "links": ["Laptop - Router: 2", "Router - Provider: 9", "Provider - Exchange: 12", "Exchange - Server: 5"], "message": { "from": "Laptop", "to": "Server", "text": "Hello", "hops": 2, "over": "udp" }, "steps": [ { "open": true }, { "run": "all" } ] }"""),
    }, uprightToo: true);

    [Fact]
    public Task Layers_are_drawn_well() => FamilyCheck.AllAsync(new[]
    {
        Scene("""{ "links": ["Laptop - Server: 20"], "message": { "from": "Laptop", "to": "Server", "text": "GET /basket", "bytes": 300, "secure": true }, "layers": true, "steps": [ { "run": "transport", "note": "Each layer puts its header in front." }, { "run": "wire" }, { "run": "all", "note": "On the way up they are taken off again." } ] }"""),
        Scene("""{ "links": ["Laptop - Home router: 2", "Home router - Web server: 20"], "message": { "from": "Laptop", "to": "Web server", "text": "GET /basket", "bytes": 300 }, "layers": true }"""),
        Scene("""{ "links": ["Laptop - Switch: 1", "Switch - Printer server: 1"], "message": { "from": "Laptop", "to": "Printer server", "text": "Page 1", "over": "udp" }, "layers": true }"""),
    }, uprightToo: true);

    [Fact]
    public Task Web_requests_are_drawn_well() => FamilyCheck.AllAsync(new[]
    {
        Scene("""{ "requests": [ { "request": "GET /basket/42", "headers": { "Accept": "application/json" }, "answer": { "status": 200, "headers": { "Content-Type": "application/json" }, "body": "{\n  \"items\": 3,\n  \"total\": 1250\n}" } } ], "steps": [ { "run": "ask", "note": "The browser asks for the basket." }, { "run": "answer", "note": "The server sends it." } ] }"""),
        Scene("""{ "requests": [ { "request": "GET /basket/42", "headers": { "Accept": "application/json" }, "answer": { "status": 200, "headers": { "Content-Type": "application/json", "Content-Length": "" }, "body": "{ \"items\": 3 }" } }, { "request": "POST /orders", "headers": { "Content-Type": "application/json", "Authorization": "Bearer 5f3c" }, "body": "{\n  \"basket\": 42\n}", "answer": { "status": 201, "headers": { "Location": "/orders/7" } } }, { "request": "GET /order/7", "answer": { "status": 404 } }, { "request": "GET /report", "answer": { "status": 503, "headers": { "Retry-After": 120 } } } ] }"""),
        Scene("""{ "requests": [ { "request": "GET /slow" }, { "request": "GET /old", "answer": { "status": 301, "headers": { "Location": "/new" } } } ], "steps": [ { "run": "ask" }, { "run": "ask" }, { "run": "answer" }, { "note": "It has moved." } ] }"""),
    }, uprightToo: true);

    [Fact]
    public Task Connections_are_drawn_well() => FamilyCheck.AllAsync(new[]
    {
        Scene("""{ "connection": { "delay": 40, "secure": true, "requests": ["GET /page: 50"] }, "steps": [ { "run": "open", "note": "First both say that they are there." }, { "run": "secure", "note": "Then they agree on a key." }, { "run": "ask", "note": "Only now the page is asked for." } ] }"""),
        Scene("""{ "connection": { "delay": 25, "secure": "old", "requests": ["GET /page: 50", "GET /style.css"] } }"""),
        Scene("""{ "connection": { "delay": 40, "secure": true, "requests": ["GET /page: 50", "GET /style.css: 20", "GET /photo.jpg: 30"], "ways": ["new", "kept", "together"] }, "steps": [ { "run": "new", "note": "A new connection for each request." }, { "run": "kept", "note": "The connection is kept open." }, { "run": "together", "note": "All are asked for at once." } ] }"""),
        Scene("""{ "connection": { "from": "Phone", "to": "Shop", "delay": 120, "requests": ["GET /a: 200", "GET /b: 100", "GET /c: 300", "GET /d: 100", "GET /e: 50"], "ways": ["kept", "together"] } }"""),
    }, uprightToo: true);

    [Fact]
    public Task Lookups_and_losses_are_drawn_well() => FamilyCheck.AllAsync(new[]
    {
        Scene("""{ "lookup": { "name": "www.shop.example", "address": "203.0.113.5" } }"""),
        Scene("""{ "lookup": { "name": "www.shop.example", "address": "203.0.113.5", "keep": 300, "asks": [ { "by": "Laptop" }, { "by": "Laptop", "after": 60 }, { "by": "Phone", "after": 100 }, { "by": "Laptop", "after": 400 } ] }, "steps": [ { "run": 1, "note": "Nobody knows the name yet." }, { "run": 2, "note": "The laptop has kept it." }, { "run": 3, "note": "The name server has kept it." }, { "run": 4, "note": "After five minutes it is too old." } ] }"""),
        Scene("""{ "lookup": { "name": "www.shop.example", "address": "203.0.113.5", "asks": [ { "by": "Laptop" }, { "by": "Laptop", "after": 5, "name": "api.shop.example", "address": "203.0.113.9" } ] } }"""),
        Scene("""{ "lost": { "delay": 40, "packets": 4, "lose": [2], "timeout": 200 }, "steps": [ { "run": 1, "note": "Every packet is answered." }, { "run": 2, "note": "This one is lost, and nobody tells the sender." }, { "run": "all" } ] }"""),
        Scene("""{ "lost": { "delay": 40, "packets": 6, "lose": [2, "answer 4"], "timeout": 200, "window": 3, "gap": 12 } }"""),
        Scene("""{ "lost": { "delay": 40, "packets": 3, "lose": ["answer 1", 2, 2], "timeout": 120 } }"""),
    }, uprightToo: true);
}
