namespace ClickTrail.Core.Video;

/// <summary>One call of a request, worked out: when it starts and ends (milliseconds after the request), and when the service works itself.</summary>
internal sealed class CallSpan
{
    public required ServiceCall Call { get; init; }
    public required int Depth { get; init; }
    /// <summary>The call this one is made in, by its place in the list; −1 for the request itself.</summary>
    public required int Parent { get; init; }
    public double Start { get; set; }
    public double End { get; set; }
    /// <summary>When it works itself; between these it waits for others.</summary>
    public List<(double From, double To)> Own { get; } = new();
    /// <summary>It did not get to its answer.</summary>
    public bool Fails { get; set; }
    /// <summary>A failure before it: it is never made.</summary>
    public bool Made { get; set; }
    public double Works => Own.Sum(o => o.To - o.From);
}

/// <summary>What happens at one moment of a request: calls that go out, and answers that come back.</summary>
internal sealed record CallMoment(double At, int Slot, IReadOnlyList<int> Calls, IReadOnlyList<int> Answers);

internal sealed record RequestRun(IReadOnlyList<CallSpan> Spans, double Total, bool Fails, IReadOnlyList<CallMoment> Moments)
{
    /// <summary>The service that works longest itself, over all calls to it.</summary>
    public (string Name, double Works) Slowest => Spans.Where(s => s.Made).GroupBy(s => s.Call.To.Trim(), StringComparer.OrdinalIgnoreCase).Select(g => (g.First().Call.To, g.Sum(s => s.Works))).MaxBy(x => x.Item2);
}

/// <summary>
/// Follows a request: a service works, calls others (one after another, or at the same time) and waits for them, and
/// answers. One that is down answers with an error, and so does everyone who waited for it.
/// </summary>
internal static class ServiceRequests
{
    /// <summary>All calls in the order they are written: the request, then what it calls.</summary>
    public static IEnumerable<ServiceCall> Calls(ServiceCall root) => root.Calls.SelectMany(Calls).Prepend(root);

    public static RequestRun Run(ServiceCall root, Func<string, bool>? down = null)
    {
        var spans = new List<CallSpan>();
        // At one and the same moment one thing can lead to the next: an answer comes back, and the next call goes out.
        var events = new List<(double At, int Slot, int Span, bool Answer)>();
        void Skip(ServiceCall call, int depth, int parent)
        {
            int i = spans.Count;
            spans.Add(new CallSpan { Call = call, Depth = depth, Parent = parent });
            foreach (var c in call.Calls) Skip(c, depth + 1, i);
        }
        (double At, int Slot, bool Fails) Go(ServiceCall call, int depth, int parent, double at, int slot)
        {
            int i = spans.Count;
            var span = new CallSpan { Call = call, Depth = depth, Parent = parent, Start = at, Made = true };
            spans.Add(span);
            events.Add((at, slot, i, false));
            slot++;
            void Work(double ms)
            {
                if (ms <= 0) return;
                span.Own.Add((at, at + ms));
                (at, slot) = (at + ms, 0);
            }
            Work(call.Ms);
            if (down?.Invoke(call.To) == true)
            {
                span.Fails = true;
                foreach (var c in call.Calls) Skip(c, depth + 1, i);
            }
            else
            {
                if (call.Together && call.Calls.Count > 0)
                {
                    var done = call.Calls.Select(c => Go(c, depth + 1, i, at, slot)).ToList();
                    double last = done.Max(d => d.At);
                    (at, slot, span.Fails) = (last, done.Where(d => d.At == last).Max(d => d.Slot), done.Any(d => d.Fails));
                }
                else foreach (var c in call.Calls)
                    if (span.Fails) Skip(c, depth + 1, i);
                    else (at, slot, span.Fails) = Go(c, depth + 1, i, at, slot);
                if (!span.Fails) Work(call.After);
            }
            span.End = at;
            events.Add((at, slot, i, true));
            return (at, slot + 1, span.Fails);
        }
        var (total, _, fails) = Go(root, 0, -1, 0, 0);
        var moments = events.GroupBy(e => (e.At, e.Slot)).OrderBy(g => g.Key.At).ThenBy(g => g.Key.Slot)
            .Select(g => new CallMoment(g.Key.At, g.Key.Slot, g.Where(e => !e.Answer).Select(e => e.Span).ToList(), g.Where(e => e.Answer).Select(e => e.Span).ToList())).ToList();
        return new RequestRun(spans, total, fails, moments);
    }
}
