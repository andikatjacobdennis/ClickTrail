using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>A message of a connection: when it leaves and when it is there, in milliseconds.</summary>
internal sealed record TripMessage(double Leaves, double Arrives, bool Back, string Text);

/// <summary>A part of a connection's work: the round trips it takes, and how long the server works in it.</summary>
internal sealed record TripPart(string Id, string Name, double From, double To, int RoundTrips, double Work, IReadOnlyList<TripMessage> Messages);

/// <summary>A stretch of a request's time: "open", "secure", "there", "work" or "back".</summary>
internal sealed record TripBar(int Request, string Part, double From, double To);

/// <summary>One way of doing several requests, with everything it takes.</summary>
internal sealed record TripWay(string Id, string Name, IReadOnlyList<TripBar> Bars, double Total);

/// <summary>What connections and requests cost in time: every question waits for its answer, one delay there and one back.</summary>
internal static class NetworkTrips
{
    public static readonly IReadOnlyList<(string Id, string Name)> Ways = new[]
    {
        ("new", "A new connection for each"), ("kept", "One connection, one after another"), ("together", "One connection, all at once"),
    };

    /// <summary>How many round trips it takes to agree on a key: none, one, or two as in the old way.</summary>
    public static int SecureTrips(string? secure) => secure is null || NetworkFamily.No(secure) ? 0 : NetworkFamily.Same(secure, "old") ? 2 : 1;

    /// <summary>A connection opened, made secure, and used for one request after another.</summary>
    public static IReadOnlyList<TripPart> Ladder(double delay, int secure, IReadOnlyList<(string Text, double Work)> requests)
    {
        var parts = new List<TripPart>();
        double now = 0;
        void Part(string id, string name, double work, params (string There, string Back)[] trips)
        {
            double from = now;
            var messages = new List<TripMessage>();
            foreach (var (there, back) in trips)
            {
                messages.Add(new TripMessage(now, now + delay, false, there));
                messages.Add(new TripMessage(now + delay + work, now + 2 * delay + work, true, back));
                now += 2 * delay + work;
            }
            parts.Add(new TripPart(id, name, from, now, trips.Length, work, messages));
        }
        Part("open", "Open the connection", 0, ("SYN: shall we talk?", "SYN ACK: yes"));
        if (secure == 1) Part("secure", "Make it secure", 0, ("ACK, hello, my half of the key", "hello, my half, my certificate"));
        if (secure == 2) Part("secure", "Make it secure", 0, ("ACK, hello, this is what I can do", "this is my certificate"), ("my half of the key", "ready"));
        for (int i = 0; i < requests.Count; i++)
            Part("ask", requests.Count > 1 ? $"Request {i + 1}" : "Ask and answer", requests[i].Work, ((i == 0 && secure == 0 ? "ACK, " : "") + requests[i].Text, "the answer"));
        return parts;
    }

    public static TripWay Way(string id, double delay, int secure, IReadOnlyList<(string Text, double Work)> requests)
    {
        var bars = new List<TripBar>();
        double now = 0;
        void Open(int request)
        {
            bars.Add(new TripBar(request, "open", now, now += 2 * delay));
            if (secure > 0) bars.Add(new TripBar(request, "secure", now, now += 2 * delay * secure));
        }
        double Ask(int request, double from)
        {
            double work = requests[request].Work;
            bars.Add(new TripBar(request, "there", from, from + delay));
            if (work > 0) bars.Add(new TripBar(request, "work", from + delay, from + delay + work));
            bars.Add(new TripBar(request, "back", from + delay + work, from + 2 * delay + work));
            return from + 2 * delay + work;
        }
        for (int i = 0; i < requests.Count; i++)
        {
            if (i == 0 || id == "new") Open(i);
            double done = Ask(i, now);
            if (id != "together") now = done;
        }
        return new TripWay(id, Ways.First(w => w.Id == id).Name, bars, bars.Max(b => b.To));
    }
}

/// <summary>A question or an answer about a name, from one column to another.</summary>
internal sealed record LookupHop(double Leaves, double Arrives, int From, int To, string Text);

/// <summary>Something kept for next time: by whom, what for, what it is, and until when (seconds after the first question).</summary>
internal sealed record LookupKept(string By, string Name, string Value, double Until);

/// <summary>One question for a name: who asked whom, how long it took, who knew it, and what everyone keeps before and after it.</summary>
internal sealed record LookupRun(string By, string Name, double After, IReadOnlyList<LookupHop> Hops, double Ms, string KnownBy, IReadOnlyList<LookupKept> Before, IReadOnlyList<LookupKept> Then);

/// <summary>Names looked up one after another, with the memories of those who asked.</summary>
internal sealed record LookupStory(IReadOnlyList<string> Columns, IReadOnlyList<LookupRun> Runs)
{
    public const string Resolver = "Provider's name server", Root = "Root server";
}

internal static class NetworkLookup
{
    /// <summary>For how long it is kept where the servers of an ending and of a name are: two days, as is usual.</summary>
    public const double ServersKept = 172800;

    public static string Ending(string name) => "." + name.Trim().TrimEnd('.').Split('.')[^1].ToLowerInvariant();
    public static string Domain(string name) => string.Join('.', name.Trim().TrimEnd('.').ToLowerInvariant().Split('.').TakeLast(2));
    public static bool IsName(string name) => name.Trim().Split('.') is { Length: > 1 } parts && parts.All(p => p.Length > 0 && p.All(c => char.IsLetterOrDigit(c) || c == '-'));

    public static IReadOnlyList<NetAsk> Asks(NetLookup l) => l.Asks.Count > 0 ? l.Asks : new[] { new NetAsk() };

    /// <summary>
    /// The asker looks in its own memory, then asks its provider's name server. That one looks in its memory too, and only
    /// asks further (the root, the ending's server, the name's own server) for what it does not know any more.
    /// </summary>
    public static LookupStory Follow(NetLookup l)
    {
        var asks = Asks(l);
        var columns = asks.Select(a => a.By.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        columns.Add(LookupStory.Resolver);
        columns.Add(LookupStory.Root);
        string NameOf(NetAsk a) => (a.Name ?? l.Name).Trim().ToLowerInvariant();
        string EndingServer(string name) => "Server for " + Ending(name);
        string OwnServer(string name) => "Server of " + Domain(name);
        foreach (var server in asks.Select(a => EndingServer(NameOf(a))).Distinct().Concat(asks.Select(a => OwnServer(NameOf(a))).Distinct())) columns.Add(server);
        int Column(string name) => columns.FindIndex(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase));
        var kept = new List<LookupKept>();
        var runs = new List<LookupRun>();
        foreach (var ask in asks)
        {
            string name = NameOf(ask), by = columns[Column(ask.By.Trim())], address = (ask.Name is null || NetworkFamily.Same(ask.Name, l.Name) ? ask.Address ?? l.Address : ask.Address ?? "").Trim();
            double now = 0;
            kept.RemoveAll(k => k.Until <= ask.After + 1e-9);
            var before = kept.ToList();
            var hops = new List<LookupHop>();
            LookupKept? Kept(string who, string what) => kept.FirstOrDefault(k => k.By == who && k.Name == what);
            void Keep(string who, string what, string value, double until) { kept.RemoveAll(k => k.By == who && k.Name == what); kept.Add(new LookupKept(who, what, value, until)); }
            void Go(string from, string to, double delay, string text) { hops.Add(new LookupHop(now, now + delay, Column(from), Column(to), text)); now += delay; }
            const string Resolver = LookupStory.Resolver, Root = LookupStory.Root;
            string known = by;
            if (Kept(by, name) is null)
            {
                Go(by, Resolver, l.Delays.Near, name + "?");
                known = Resolver;
                double until;
                if (Kept(Resolver, name) is { } mine) until = mine.Until;
                else
                {
                    string ending = Ending(name), domain = Domain(name);
                    if (Kept(Resolver, domain) is null)
                    {
                        if (Kept(Resolver, ending) is null)
                        {
                            Go(Resolver, Root, l.Delays.Root, name + "?");
                            Go(Root, Resolver, l.Delays.Root, "ask the server for " + ending);
                            Keep(Resolver, ending, "its server", ask.After + ServersKept);
                        }
                        Go(Resolver, EndingServer(name), l.Delays.Ending, name + "?");
                        Go(EndingServer(name), Resolver, l.Delays.Ending, "ask the server of " + domain);
                        Keep(Resolver, domain, "its server", ask.After + ServersKept);
                    }
                    Go(Resolver, OwnServer(name), l.Delays.Own, name + "?");
                    Go(OwnServer(name), Resolver, l.Delays.Own, $"{address}, for {l.Keep.ToString("0.##", CultureInfo.InvariantCulture)} s");
                    known = OwnServer(name);
                    until = ask.After + l.Keep;
                    Keep(Resolver, name, address, until);
                }
                Go(Resolver, by, l.Delays.Near, address);
                if (until > ask.After) Keep(by, name, address, until);
                kept.RemoveAll(k => k.Until <= ask.After + 1e-9);
            }
            runs.Add(new LookupRun(by, name, ask.After, hops, now, known, before, kept.ToList()));
        }
        return new LookupStory(columns, runs);
    }
}

/// <summary>A packet, or an answer to one, on its way.</summary>
internal sealed record LostPacket(int Number, int Try, double Leaves, double Arrives, bool Answer, bool Lost, bool Again);

/// <summary>A wait for an answer that did not come in time.</summary>
internal sealed record LostTimer(int Number, double From, double Until);

internal sealed record LostRun(IReadOnlyList<LostPacket> Packets, IReadOnlyList<LostTimer> Timers, IReadOnlyList<(int Number, double At)> Answered, double Total)
{
    public int Sent => Packets.Count(p => !p.Answer);
    public int Lost => Packets.Count(p => p.Lost);
}

/// <summary>Packets sent with a limit on how many may be unanswered; what is not answered in time is sent again.</summary>
internal static class NetworkLoss
{
    /// <summary>"2" is packet 2, "answer 2" the answer to it; null when it is neither.</summary>
    public static (int Number, bool Answer)? Read(string text)
    {
        var parts = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool answer = parts.Length == 2 && (NetworkFamily.Same(parts[0], "answer") || NetworkFamily.Same(parts[0], "ack")), packet = parts.Length == 2 && NetworkFamily.Same(parts[0], "packet");
        return (parts.Length == 1 || answer || packet) && int.TryParse(parts[^1], NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? (number, answer) : null;
    }

    public static LostRun Follow(int packets, double delay, double timeout, int window, double gap, IEnumerable<(int Number, bool Answer)> lose)
    {
        var losing = lose.ToList();
        var sent = new List<LostPacket>();
        var timers = new List<LostTimer>();
        var answered = new List<(int, double)>();
        var (has, done, tries) = (new HashSet<int>(), new HashSet<int>(), new int[packets + 1]);
        var events = new PriorityQueue<(string What, int Number, int Try, double From), (double At, int Order, int Turn)>();
        double free = 0;
        int next = 1, turn = 0;
        void Later(double at, int order, string what, int number, int attempt = 0, double from = 0) => events.Enqueue((what, number, attempt, from), (at, order, turn++));
        bool Loses(int number, bool answer) => losing.Remove((number, answer));
        void Send(int number, double now)
        {
            double at = Math.Max(now, free);
            free = at + gap;
            bool lost = Loses(number, false);
            sent.Add(new LostPacket(number, ++tries[number], at, at + delay, false, lost, tries[number] > 1));
            if (!lost) Later(at + delay, 0, "there", number);
            Later(at + timeout, 2, "timer", number, tries[number], at);
        }
        void SendMore(double now)
        {
            int oldest = Enumerable.Range(1, packets).FirstOrDefault(i => !done.Contains(i), packets + 1);
            while (next <= packets && next < oldest + window) Send(next++, now);
        }
        SendMore(0);
        double total = 0;
        while (done.Count < packets && events.TryDequeue(out var e, out var when))
        {
            switch (e.What)
            {
                case "there":
                    bool again = !has.Add(e.Number), lost = Loses(e.Number, true);
                    sent.Add(new LostPacket(e.Number, 1, when.At, when.At + delay, true, lost, again));
                    if (!lost) Later(when.At + delay, 1, "answered", e.Number);
                    break;
                case "answered":
                    if (!done.Add(e.Number)) break;
                    answered.Add((e.Number, when.At));
                    total = when.At;
                    SendMore(when.At);
                    break;
                default:
                    if (done.Contains(e.Number) || e.Try != tries[e.Number]) break;
                    timers.Add(new LostTimer(e.Number, e.From, when.At));
                    Send(e.Number, when.At);
                    break;
            }
        }
        return new LostRun(sent.OrderBy(p => p.Leaves).ToList(), timers, answered, total);
    }
}
