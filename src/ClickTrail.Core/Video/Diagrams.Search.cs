namespace ClickTrail.Core.Video;

public static partial class DiagramLayout
{
    /// <summary>How many times the search shakes the best order and improves it.</summary>
    internal const int SearchTries = 64;

    /// <summary>
    /// The largest graph searched, in boxes, points and lines. On random layered graphs the search took away 22 % of the
    /// crossings the sweeps left at about 100, 5 % at 250 to 500, 2 % at 1100, and none at 2000 or more, where it only
    /// took time.
    /// </summary>
    internal const int SearchLimit = 1500;

    /// <summary>
    /// Fewer crossings than the sweeps of <see cref="Order"/> found, by iterated local search (Lourenço, Martin and
    /// Stützle, "Iterated local search", 2003). The best order so far is shaken: one to four times, two boxes of the same
    /// lane in a layer, picked at random, change places. It is then improved by one sweep down and one up
    /// (<see cref="OneSided"/>) and by <see cref="Transpose"/>. It takes the best's place only when it has fewer
    /// crossings. Taking orders that tie as well took a few more crossings away, but it drifted from the sweeps' order,
    /// whose lines run straightest: on the benchmark's 18 random graphs, 43 crossings and 426 bends against 46 and 396.
    ///
    /// A genetic search was measured against it with the same work: a population of 8, parents chosen by tournament,
    /// each layer's order taken from one parent or the other, and the same shaking and improving (a memetic algorithm,
    /// after Moscato, 1989, and the evolutionary layering of Utech, Branke, Schmeck and Eades, 1998). On 300 random
    /// layered graphs the sweeps left 7128 crossings; the genetic search 5639 to 5886; the same without taking layers
    /// from two parents 5626; this search 5676. Drawn, on the benchmark's random graphs, the sweeps alone left 76
    /// crossings and 410 bends, the genetic search 51 and 386, and this search 46 and 396. Taking layers from two parents
    /// added nothing, so the simpler search is used.
    ///
    /// The shaking comes from a fixed seed, and the number of tries is fixed, never taken from the clock: the same diagram
    /// always gives the same order. The order returned has strictly fewer crossings than
    /// <paramref name="start"/>, or is <paramref name="start"/>.
    /// </summary>
    internal static List<List<int>> Searched(List<List<int>> start, List<List<int>> up, List<List<int>> down, List<int> laneOf)
    {
        long startCrossings = Crossings(start, down);
        if (startCrossings == 0 || start.Count < 2) return start;
        if (start.Sum(r => r.Count) + down.Sum(d => d.Count) > SearchLimit) return start;
        ulong state = 0x9E3779B97F4A7C15UL;
        int Next(int below)
        {
            state = state * 6364136223846793005UL + 1442695040888963407UL;
            return (int)((state >> 33) % (ulong)Math.Max(1, below));
        }
        var best = start.Select(r => r.ToList()).ToList();
        long fewest = startCrossings;
        for (int t = 0; t < SearchTries && fewest > 0; t++)
        {
            var layers = best.Select(r => r.ToList()).ToList();
            for (int k = 1 + Next(4); k > 0; k--)
            {
                var row = layers[Next(layers.Count)];
                if (row.Count < 2) continue;
                int a = Next(row.Count), b = Next(row.Count);
                if (a != b && laneOf[row[a]] == laneOf[row[b]]) (row[a], row[b]) = (row[b], row[a]);
            }
            for (int l = 1; l < layers.Count; l++) layers[l] = OneSided(layers[l], layers[l - 1], up, laneOf);
            for (int l = layers.Count - 2; l >= 0; l--) layers[l] = OneSided(layers[l], layers[l + 1], down, laneOf);
            Transpose(layers, up, down, laneOf);
            long crossings = Crossings(layers, down);
            if (crossings < fewest) (best, fewest) = (layers, crossings);
        }
        return fewest < startCrossings ? best : start;
    }
}
