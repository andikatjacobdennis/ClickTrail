namespace ClickTrail.Core.Video;

/// <summary>Something put in the queue or taken out of it: when, by which lane, and what the queue holds after it.</summary>
internal sealed record LaneMove(double At, int Lane, int Item, bool In, IReadOnlyList<int> Then);

internal sealed record QueueRun(IReadOnlyList<LaneBlock> Blocks, IReadOnlyList<LaneMove> Moves, double Total)
{
    /// <summary>What it holds after everything that happens at one moment.</summary>
    public IReadOnlyList<(double At, int Count)> Settled { get; } = Moves.GroupBy(m => Math.Round(m.At, 6)).Select(g => (g.Last().At, g.Last().Then.Count)).ToList();
    public int Most => Settled.Select(s => s.Count).DefaultIfEmpty(0).Max();
}

/// <summary>Producers and consumers with a queue between them that holds only so many.</summary>
internal static class LaneQueues
{
    public sealed record Maker(double Start, double Every, int Items);
    public sealed record Taker(double Start, double Every);

    /// <summary>
    /// A producer makes one, then puts it in; when the queue is full it waits for room. A consumer takes the oldest and works
    /// on it; when the queue is empty it waits for one. Who has waited longest is next. Lanes: the producers, then the consumers.
    /// </summary>
    public static QueueRun Run(IReadOnlyList<Maker> makers, IReadOnlyList<Taker> takers, int size)
    {
        var blocks = new List<LaneBlock>();
        var moves = new List<LaneMove>();
        var queue = new List<int>();
        var events = new PriorityQueue<Action, (double At, int Lane, int Turn)>();
        var full = new List<(int Lane, int Item, double Since)>();
        var empty = new List<(int Lane, double Since)>();
        var made = new int[makers.Count];
        int turn = 0, items = 0, all = makers.Sum(m => m.Items), taken = 0;
        void At(double at, int lane, Action what) => events.Enqueue(what, (at, lane, turn++));

        void Make(int lane, double at)
        {
            if (made[lane]++ >= makers[lane].Items) return;
            int item = ++items;
            blocks.Add(new LaneBlock(lane, at, at + makers[lane].Every, "make", "makes " + item, item));
            At(at + makers[lane].Every, lane, () => { full.Add((lane, item, at + makers[lane].Every)); Settle(at + makers[lane].Every); });
        }

        // Whatever can go in goes in, whatever can be taken is taken, until nothing more can happen at this moment.
        void Settle(double now)
        {
            for (bool more = true; more;)
            {
                more = false;
                if (full.Count > 0 && queue.Count < size)
                {
                    var (lane, item, since) = full[0];
                    full.RemoveAt(0);
                    if (now > since + 1e-9) blocks.Add(new LaneBlock(lane, since, now, "full", "waits: full", item));
                    queue.Add(item);
                    moves.Add(new LaneMove(now, lane, item, true, queue.ToList()));
                    Make(lane, now);
                    more = true;
                }
                if (empty.Count > 0 && queue.Count > 0)
                {
                    var (lane, since) = empty[0];
                    empty.RemoveAt(0);
                    int item = queue[0];
                    queue.RemoveAt(0);
                    taken++;
                    if (now > since + 1e-9) blocks.Add(new LaneBlock(lane, since, now, "empty", "waits: empty", item));
                    moves.Add(new LaneMove(now, lane, item, false, queue.ToList()));
                    double end = now + takers[lane - makers.Count].Every;
                    blocks.Add(new LaneBlock(lane, now, end, "use", "uses " + item, item));
                    At(end, lane, () => { empty.Add((lane, end)); Settle(end); });
                    more = true;
                }
            }
        }

        for (int i = 0; i < makers.Count; i++) { int lane = i; At(makers[i].Start, lane, () => Make(lane, makers[lane].Start)); }
        for (int i = 0; i < takers.Count; i++) { int lane = makers.Count + i; double start = takers[i].Start; At(start, lane, () => { empty.Add((lane, start)); Settle(start); }); }
        while (events.TryDequeue(out var what, out _) && (taken < all || events.Count > 0 || true)) what();
        return new QueueRun(blocks.OrderBy(b => b.From).ThenBy(b => b.Lane).ToList(), moves, blocks.Select(b => b.To).DefaultIfEmpty(1).Max());
    }
}
