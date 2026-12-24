using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>What a device does with a message that is not for it: nothing (an end), pass it on by its network address (a router), or by its link address (a switch).</summary>
internal enum NetRole { End, Router, Switch }

internal sealed record NetLook(string Id, string Icon, NetRole Role, string[] Words);

internal sealed record NetLink(int A, int B, double Delay)
{
    public int Other(int place) => place == A ? B : A;
    public bool Joins(int a, int b) => A == a && B == b || A == b && B == a;
}

/// <summary>The places and links of a network scene, and the fastest way between two of them.</summary>
internal sealed record NetMap(IReadOnlyList<NetPlace> Places, IReadOnlyList<NetLink> Links, IReadOnlyList<string> Problems)
{
    public int Find(string? name) => Enumerable.Range(0, Places.Count).FirstOrDefault(i => NetworkFamily.Same(Places[i].Name, name), -1);
    public NetLook Look(int place) => NetworkRoutes.LookOf(Places[place], Links.Count(l => l.A == place || l.B == place) > 1);
    public NetRole Role(int place) => Look(place).Role;
    public double? Delay(int a, int b) => Links.Where(l => l.Joins(a, b)).Select(l => (double?)l.Delay).Min();
    public double Delay(IReadOnlyList<int> way) => Enumerable.Range(1, Math.Max(0, way.Count - 1)).Sum(i => Delay(way[i - 1], way[i]) ?? 0);

    /// <summary>
    /// The way with the least delay in all; of two as fast, the one with fewer links. Laptops, phones and servers do not
    /// pass on what is not for them, so a way through one of them is only taken when there is no other.
    /// </summary>
    public IReadOnlyList<int>? Way(int from, int to) => Fastest(from, to, i => Role(i) != NetRole.End) ?? Fastest(from, to, _ => true);

    private List<int>? Fastest(int from, int to, Func<int, bool> through)
    {
        int n = Places.Count;
        if (from < 0 || to < 0 || from == to) return null;
        var best = Enumerable.Repeat((Delay: double.PositiveInfinity, Links: int.MaxValue), n).ToArray();
        var before = Enumerable.Repeat(-1, n).ToArray();
        var done = new bool[n];
        best[from] = (0, 0);
        while (true)
        {
            int at = -1;
            for (int i = 0; i < n; i++) if (!done[i] && best[i].Links < int.MaxValue && (at < 0 || Less(best[i], best[at]))) at = i;
            if (at < 0) return null;
            if (at == to) break;
            done[at] = true;
            if (at != from && !through(at)) continue;
            foreach (var link in Links.Where(l => l.A == at || l.B == at))
            {
                var next = (best[at].Delay + link.Delay, best[at].Links + 1);
                if (Less(next, best[link.Other(at)])) (best[link.Other(at)], before[link.Other(at)]) = (next, at);
            }
        }
        var way = new List<int> { to };
        while (way[0] != from) way.Insert(0, before[way[0]]);
        return way;
    }

    private static bool Less((double Delay, int Links) a, (double Delay, int Links) b) => a.Delay < b.Delay - 1e-9 || Math.Abs(a.Delay - b.Delay) <= 1e-9 && a.Links < b.Links;
}

/// <summary>What a message's headers say while it is on its way.</summary>
internal sealed record NetHeader(int LinkFrom, int LinkTo, string From, string To, int FromPort, int ToPort, int Hops);

/// <summary>A message at a place: when it is there, and what its headers say when it goes on (at the end: as it came).</summary>
internal sealed record NetStop(int Place, double At, bool Back, NetHeader Header, bool NewLink, bool FewerHops, bool NewAddress, bool Dropped, bool Last);

/// <summary>A message on its whole way, there and back.</summary>
internal sealed record NetTrip(IReadOnlyList<int> Way, IReadOnlyList<NetStop> Stops, int Door, string Outside)
{
    public double Total => Stops[^1].At;
    public bool Dropped => Stops[^1].Dropped;
}

internal static partial class NetworkRoutes
{
    public static readonly IReadOnlyList<NetLook> Looks = new NetLook[]
    {
        new("laptop", "laptop", NetRole.End, new[] { "laptop", "notebook" }), new("computer", "monitor", NetRole.End, new[] { "computer", "desktop", " pc", "browser" }),
        new("phone", "phone", NetRole.End, new[] { "phone", "mobile", "tablet" }), new("firewall", "shield", NetRole.Router, new[] { "firewall" }),
        new("router", "branch", NetRole.Router, new[] { "router", "gateway", "provider", "exchange", "backbone" }), new("switch", "menu", NetRole.Switch, new[] { "switch", "hub", "bridge" }),
        new("wifi", "wifi", NetRole.Switch, new[] { "wifi", "wi-fi", "wireless", "access point" }), new("cloud", "cloud", NetRole.Router, new[] { "cloud", "internet" }),
        new("database", "database", NetRole.End, new[] { "database" }), new("server", "server", NetRole.End, new[] { "server", "site", "shop", "service" }),
    };

    /// <summary>What a place is: as given, or by its name; without either a router when messages can only go through it, else a server.</summary>
    public static NetLook LookOf(NetPlace p, bool between) =>
        Looks.FirstOrDefault(l => NetworkFamily.Same(l.Id, p.Kind)) ?? Looks.FirstOrDefault(l => l.Words.Any(w => (" " + p.Name.ToLowerInvariant()).Contains(w, StringComparison.Ordinal)))
        ?? Looks.First(l => l.Id == (between ? "router" : "server"));

    [GeneratedRegex(@"\s*(?:<->|<-->|-->|->|--|↔|→|–|—|\s-\s)\s*")]
    private static partial Regex Joined();
    [GeneratedRegex(@"^(\d+(?:\.\d+)?)\s*(ms|s)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Time();

    /// <summary>"20", "20 ms" and "0.02 s" are 20 milliseconds; null when it is not a time.</summary>
    public static double? Milliseconds(string text) => Time().Match(text.Trim()) is { Success: true } m
        ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * (m.Groups[2].Value.Equals("s", StringComparison.OrdinalIgnoreCase) ? 1000 : 1) : null;

    /// <summary>"GET /page: 50" is "GET /page" and 50; without a time at the end the whole is the text.</summary>
    public static (string Text, double? Ms) Timed(string line)
    {
        int colon = line.LastIndexOf(':');
        return colon > 0 && Milliseconds(line[(colon + 1)..]) is { } ms ? (line[..colon].Trim(), ms) : (line.Trim(), null);
    }

    public static NetMap Read(Network n)
    {
        var problems = new List<string>();
        var places = n.Places.ToList();
        var links = new List<NetLink>();
        int Place(string name)
        {
            int i = places.FindIndex(p => NetworkFamily.Same(p.Name, name));
            if (i >= 0) return i;
            places.Add(new NetPlace { Name = name.Trim() });
            return places.Count - 1;
        }
        for (int i = 0; i < n.Places.Count; i++)
        {
            var p = n.Places[i];
            if (string.IsNullOrWhiteSpace(p.Name)) problems.Add($"place {i + 1} has no \"name\".");
            else if (n.Places.FindIndex(o => NetworkFamily.Same(o.Name, p.Name)) < i) problems.Add($"\"{p.Name}\" is given twice in \"places\".");
            if (p.Kind is { } kind && !Looks.Any(l => NetworkFamily.Same(l.Id, kind))) problems.Add($"\"{p.Name}\": there is no kind \"{kind}\". Use {string.Join(", ", Looks.Select(l => l.Id))}{(UnknownNames.Nearest(kind, Looks.Select(l => l.Id)) is { } near ? $"; did you mean \"{near}\"?" : ".")}");
            if (p.Address is { } address && !IsAddress(address)) problems.Add($"\"{p.Name}\": \"{address}\" is not an address. Write four numbers from 0 to 255: \"192.168.1.10\".");
        }
        foreach (var line in n.Links.Where(l => !string.IsNullOrWhiteSpace(l)))
        {
            int colon = line.LastIndexOf(':');
            double? delay = colon < 0 ? null : Milliseconds(line[(colon + 1)..]);
            var ends = Joined().Split((colon < 0 ? line : line[..colon]).Trim());
            if (ends.Length < 2 || ends.Any(string.IsNullOrWhiteSpace)) { problems.Add($"the link \"{line.Trim()}\" is written \"Laptop - Router: 2\", with its delay in milliseconds after the colon."); continue; }
            if (delay is null) { problems.Add($"the link \"{line.Trim()}\" needs its delay in milliseconds: \"{string.Join(" - ", ends.Select(e => e.Trim()))}: 10\"."); continue; }
            for (int i = 1; i < ends.Length; i++)
            {
                int a = Place(ends[i - 1]), b = Place(ends[i]);
                if (a == b) problems.Add($"\"{ends[i].Trim()}\" cannot be linked to itself.");
                else links.Add(new NetLink(a, b, delay.Value));
            }
        }
        return new NetMap(places, links, problems);
    }

    public static bool IsAddress(string text) => IPAddress.TryParse(text.Trim(), out var a) && a.AddressFamily == AddressFamily.InterNetwork && text.Count(c => c == '.') == 3;

    /// <summary>An address that is only good inside a home or a firm: outside, a router puts its own in its place.</summary>
    public static bool Private(string address)
    {
        var b = IPAddress.Parse(address.Trim()).GetAddressBytes();
        return b[0] == 10 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168;
    }

    /// <summary>The addresses of both ends: as given, else ones that go together.</summary>
    private static (string From, string To) Addresses(NetPlace from, NetPlace to)
    {
        string? a = from.Address?.Trim(), b = to.Address?.Trim();
        return (a ?? (b is null || Private(b) ? "10.0.1.10" : "198.51.100.10"), b ?? (a is null || Private(a) ? "10.0.2.20" : "203.0.113.20"));
    }

    /// <summary>The way a message goes: the one given, or the fastest; null when there is none.</summary>
    public static IReadOnlyList<int>? WayOf(NetMap map, NetMessage m)
    {
        if (m.Path is not { Count: > 0 } path) return map.Way(map.Find(m.From), map.Find(m.To));
        var way = path.Select(map.Find).ToList();
        return way.Count > 1 && way.All(i => i >= 0) && Enumerable.Range(1, way.Count - 1).All(i => map.Delay(way[i - 1], way[i]) is not null) ? way : null;
    }

    public static int PortOf(NetMessage m) => m.Port ?? (NetworkFamily.Same(m.Over, "udp") ? 53 : m.Secure ? 443 : 80);

    /// <summary>
    /// The message at every place on its way. A router takes the frame off and puts a new one on (new link addresses), and
    /// takes one from the hop count; at nought the message is thrown away. A switch passes on what it gets as it is. When a
    /// private address talks to a public one, the first router puts its own address in, and the right one back in the answer.
    /// </summary>
    public static NetTrip Follow(NetMap map, NetMessage m, IReadOnlyList<int> way)
    {
        var (from, to) = Addresses(map.Places[way[0]], map.Places[way[^1]]);
        int door = Private(from) && !Private(to) ? way.Skip(1).SkipLast(1).FirstOrDefault(i => map.Role(i) == NetRole.Router, -1) : -1;
        string outside = door < 0 ? from : map.Places[door].Address?.Trim() is { } own && !Private(own) ? own : "198.51.100.1";
        const int Own = 50412;
        var stops = new List<NetStop>();
        double now = 0;
        bool Go(IReadOnlyList<int> path, bool back, NetHeader h)
        {
            // The next one that opens the frame: switches on the way do not.
            int Next(int i) => path.Skip(i + 1).First(p => p == path[^1] || map.Role(p) != NetRole.Switch);
            h = h with { LinkFrom = path[0], LinkTo = Next(0) };
            stops.Add(new NetStop(path[0], now, back, h, false, false, false, false, false));
            for (int i = 1; i < path.Count; i++)
            {
                now += map.Delay(path[i - 1], path[i]) ?? 0;
                if (i == path.Count - 1) { stops.Add(new NetStop(path[i], now, back, h, false, false, false, false, true)); return true; }
                if (map.Role(path[i]) == NetRole.Switch) { stops.Add(new NetStop(path[i], now, back, h, false, false, false, false, false)); continue; }
                h = h with { Hops = h.Hops - 1 };
                if (h.Hops <= 0) { stops.Add(new NetStop(path[i], now, back, h, false, true, false, true, true)); return false; }
                bool translates = path[i] == door;
                h = h with { LinkFrom = path[i], LinkTo = Next(i), From = translates && !back ? outside : h.From, To = translates && back ? from : h.To };
                stops.Add(new NetStop(path[i], now, back, h, true, true, translates, false, false));
            }
            return true;
        }
        int port = PortOf(m);
        if (Go(way, false, new NetHeader(0, 0, from, to, Own, port, m.Hops)) && m.Answer is { } answer)
        {
            now += answer.Work;
            Go(way.Reverse().ToList(), true, new NetHeader(0, 0, to, outside, port, Own, 64));
        }
        return new NetTrip(way, stops, door, outside);
    }

    /// <summary>The delay from one to the other: as given, or along the fastest way through the links.</summary>
    public static (double? Delay, string? Problem) Between(Network n, string? from, string? to, double? given)
    {
        if (given is { } delay) return delay > 0 ? (delay, null) : (null, "\"delay\" is how long a message is on its way, in milliseconds: more than 0.");
        if (n.Links.Count == 0) return (null, "it needs a \"delay\" (milliseconds one way), or \"links\" with \"from\" and \"to\".");
        var map = Read(n);
        if (map.Problems.Count > 0) return (null, map.Problems[0]);
        foreach (var (name, what) in new[] { (from, "from"), (to, "to") }) if (map.Find(name) < 0) return (null, $"\"{what}\" is one of the places in \"links\": {string.Join(", ", map.Places.Select(p => $"\"{p.Name}\""))}.");
        return map.Way(map.Find(from), map.Find(to)) is { } way ? (map.Delay(way), null) : (null, $"there is no way from \"{from}\" to \"{to}\" through the \"links\".");
    }
}

/// <summary>One layer round the data: what it puts in front and behind, and what for.</summary>
internal sealed record NetWrap(string Id, string Sign, string Name, int Front, int Behind, string Does)
{
    public int Bytes => Front + Behind;
}

/// <summary>How a program's data is wrapped and cut up for the wire: the first frame, how many there are, and all their bytes.</summary>
internal sealed record NetSizes(int Data, IReadOnlyList<NetWrap> Wraps, int Frames, int FirstData, int Padding, int First, int Total)
{
    public double Share => Total == 0 ? 0 : Data / (double)Total;
}

internal static class NetworkSizes
{
    /// <summary>A frame holds at most 1500 bytes and at least 46; what is shorter is filled up.</summary>
    public const int MostInside = 1500, LeastInside = 46;
    private const int Link = 18, Ip = 20, Tcp = 20, Udp = 8, SealFront = 5, SealBehind = 17, Record = 16384;

    /// <summary>The layers from the inside out.</summary>
    public static IReadOnlyList<NetWrap> Wraps(bool udp, bool secure)
    {
        var wraps = new List<NetWrap>();
        if (secure) wraps.Add(new NetWrap("encryption", "TLS", "Encryption", SealFront, SealBehind, "so that nobody else can read it"));
        wraps.Add(udp ? new NetWrap("transport", "UDP", "Transport", Udp, 0, "which program") : new NetWrap("transport", "TCP", "Transport", Tcp, 0, "which program, in what order"));
        wraps.Add(new NetWrap("network", "IP", "Network", Ip, 0, "which computer"));
        wraps.Add(new NetWrap("link", "Link", "Link", 14, 4, "the next device on the wire"));
        return wraps;
    }

    private static int Frame(int insideIp) => Math.Max(LeastInside, Ip + insideIp) + Link;

    public static NetSizes Of(int data, bool udp, bool secure)
    {
        int seal = secure ? (SealFront + SealBehind) * Math.Max(1, (data + Record - 1) / Record) : 0;
        // Over TCP every packet has a header of its own; over UDP the network layer cuts the one packet up, and only the first piece has the UDP header.
        int whole = udp ? Udp + data : data + seal, most = MostInside - Ip - (udp ? 0 : Tcp), each = udp ? 0 : Tcp;
        int frames = Math.Max(1, (whole + most - 1) / most), last = whole - (frames - 1) * most;
        int first = frames > 1 ? most : last;
        int firstData = udp ? first - Udp : first - (secure ? frames > 1 ? SealFront : seal : 0);
        return new NetSizes(data, Wraps(udp, secure), frames, firstData, Math.Max(0, LeastInside - Ip - each - first), Frame(each + first), (frames - 1) * Frame(each + most) + Frame(each + last));
    }

    public static NetSizes Of(NetMessage m) => Of(BytesOf(m.Text, m.Bytes), NetworkFamily.Same(m.Over, "udp"), m.Secure);
    public static NetSizes Of(NetMessage m, NetAnswer a) => Of(BytesOf(a.Text, a.Bytes), NetworkFamily.Same(m.Over, "udp"), m.Secure);
    public static int BytesOf(string text, int? given) => given ?? System.Text.Encoding.UTF8.GetByteCount(text);
}

/// <summary>Links as short texts, "Laptop - Router: 2", or with their parts named: { "from": "Laptop", "to": "Router", "delay": 2 }.</summary>
public sealed class NetworkLinksConverter : JsonConverter<List<string>>
{
    public override List<string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var read = JsonDocument.ParseValue(ref reader);
        var links = new List<string>();
        foreach (var one in read.RootElement.ValueKind == JsonValueKind.Array ? read.RootElement.EnumerateArray().ToArray() : new[] { read.RootElement })
        {
            if (one.ValueKind == JsonValueKind.String) links.Add(one.GetString()!);
            else if (one.ValueKind == JsonValueKind.Object && Part(one, "from") is { } from && Part(one, "to") is { } to) links.Add($"{from} - {to}{(Part(one, "delay") is { } delay ? ": " + delay : "")}");
            else if (one.ValueKind != JsonValueKind.Null) throw new JsonException("A link of a network is a text such as \"Laptop - Router: 2\": the two places and the delay in milliseconds.");
        }
        return links;

        static string? Part(JsonElement one, string name)
        {
            foreach (var p in one.EnumerateObject()) if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p.Value.ToString();
            return null;
        }
    }

    public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var l in value) writer.WriteStringValue(l);
        writer.WriteEndArray();
    }
}
