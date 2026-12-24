namespace ClickTrail.Core.Video;

/// <summary>One thing asked for: where it is found or put, and what has to go for it (-1: nothing).</summary>
/// <param name="Key">The number of the page or the block.</param>
/// <param name="Last">What the choice rests on: when the one that goes came in, was last used, or is needed next (-1: never again).</param>
/// <param name="Then">What every place of the set holds after it (-1: nothing).</param>
internal sealed record CacheStep(int At, int Key, int Set, int Way, bool Hit, int Out, int Last, IReadOnlyList<int> Then);

/// <summary>
/// A store that holds only so much: memory with its page frames, or a cache with its lines. What is asked for is there (a
/// hit), or is brought in (a miss), and when its set is full, one has to go by the rule.
/// </summary>
internal static class CacheRuns
{
    public static readonly IReadOnlyList<(string Id, string Name, string Why)> Rules = new[]
    {
        ("first", "First in, first out", "has been there longest"),
        ("least", "Least recently used", "has not been used for the longest time"),
        ("best", "The best possible", "is needed again last of all"),
    };

    /// <summary>The rule under its usual short names too: "fifo", "lru", "optimal".</summary>
    public static string RuleOf(string text) => text.Trim().ToLowerInvariant() switch { "fifo" => "first", "lru" => "least", "optimal" or "opt" => "best", var other => other };

    public static IReadOnlyList<CacheStep> Run(IReadOnlyList<int> keys, int sets, int ways, string rule)
    {
        var held = Enumerable.Range(0, sets).Select(_ => Enumerable.Repeat(-1, ways).ToArray()).ToArray();
        var came = new Dictionary<int, int>();
        var used = new Dictionary<int, int>();
        var steps = new List<CacheStep>();
        for (int i = 0; i < keys.Count; i++)
        {
            int key = keys[i], set = key % sets, way = Array.IndexOf(held[set], key), gone = -1, last = -1;
            bool hit = way >= 0;
            if (!hit)
            {
                way = Array.IndexOf(held[set], -1);
                if (way < 0)
                {
                    int Next(int k) { for (int j = i + 1; j < keys.Count; j++) if (keys[j] == k) return j; return int.MaxValue; }
                    // Of two that are never needed again, the one that has been there longer goes.
                    gone = rule switch
                    {
                        "least" => held[set].OrderBy(k => used[k]).First(),
                        "best" => held[set].OrderByDescending(Next).ThenBy(k => came[k]).First(),
                        _ => held[set].OrderBy(k => came[k]).First(),
                    };
                    last = rule switch { "least" => used[gone], "best" => Next(gone) is var next && next == int.MaxValue ? -1 : next, _ => came[gone] };
                    way = Array.IndexOf(held[set], gone);
                }
                held[set][way] = key;
                came[key] = i;
            }
            used[key] = i;
            steps.Add(new CacheStep(i, key, set, way, hit, gone, last, held[set].ToArray()));
        }
        return steps;
    }

    /// <summary>What one costs on average: the time of a hit, and for the share of the misses the time to fetch it as well.</summary>
    public static double Average(IReadOnlyList<CacheStep> steps, double hit, double miss) => hit + miss * steps.Count(s => !s.Hit) / Math.Max(1, steps.Count);

    /// <summary>The addresses of a grid's cells in the order they are read: row by row, or column by column. Rows lie one after another in memory.</summary>
    public static IReadOnlyList<int> Walk(int rows, int columns, bool byColumns) =>
        byColumns ? Enumerable.Range(0, columns).SelectMany(c => Enumerable.Range(0, rows).Select(r => r * columns + c)).ToList() : Enumerable.Range(0, rows * columns).ToList();
}
