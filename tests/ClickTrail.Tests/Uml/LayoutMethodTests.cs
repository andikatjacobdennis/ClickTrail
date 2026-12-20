using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Uml;

/// <summary>
/// The layout's methods, each proved on its own against brute force on many small problems made at random (always the
/// same for the same seed): the network simplex method finds the least cost there is and meets every constraint, says
/// so when no answer exists, and starts each connected part at 0; the accumulator tree counts the same crossings as
/// comparing every pair of lines; and the exact one-sided order has no more crossings than any other order of its layer.
/// </summary>
public sealed class LayoutMethodTests
{
    /// <summary>Whole numbers at random, the same for the same seed (a linear congruential sequence).</summary>
    private sealed class Seeded(int seed)
    {
        private ulong _state = (ulong)seed * 6364136223846793005UL + 1442695040888963407UL;

        public int Next(int below)
        {
            _state = _state * 6364136223846793005UL + 1442695040888963407UL;
            return (int)((_state >> 33) % (ulong)below);
        }
    }

    [Fact]
    public void Network_simplex_puts_a_diamond_in_three_layers()
    {
        var solver = new NetworkSimplex(4);
        solver.Add(0, 1, 1, 1);
        solver.Add(0, 2, 1, 1);
        solver.Add(1, 3, 1, 1);
        solver.Add(2, 3, 1, 1);
        Assert.Equal(new long[] { 0, 1, 1, 2 }, solver.Solve());
    }

    [Fact]
    public void Network_simplex_starts_each_connected_part_at_zero()
    {
        var solver = new NetworkSimplex(5);
        solver.Add(0, 1, 1, 3);
        solver.Add(2, 3, 2, 1);
        Assert.Equal(new long[] { 0, 3, 0, 1, 0 }, solver.Solve());
    }

    [Fact]
    public void Network_simplex_says_when_the_constraints_cannot_all_be_met()
    {
        var solver = new NetworkSimplex(3);
        solver.Add(0, 1, 1, 1);
        solver.Add(1, 2, 1, 1);
        solver.Add(2, 0, 1, -1);
        Assert.Throws<InvalidOperationException>(() => solver.Solve());
    }

    [Fact]
    public void Network_simplex_finds_the_least_cost_of_small_problems_and_meets_every_constraint()
    {
        var random = new Seeded(7);
        int solved = 0, impossible = 0;
        for (int trial = 0; trial < 300; trial++)
        {
            int n = 2 + random.Next(3);
            var edges = new List<(int Tail, int Head, long Weight, long Length)>();
            int count = 1 + random.Next(6);
            for (int e = 0; e < count; e++)
            {
                int tail = random.Next(n), head = random.Next(n);
                if (tail != head) edges.Add((tail, head, random.Next(4), random.Next(5) - 2));
            }
            // Every answer worth trying: a vertex of the problem spans at most 2 for each of the n - 1 tree edges.
            int top = 2 * (n - 1);
            long best = long.MaxValue;
            var x = new long[n];
            void Try(int k)
            {
                if (k == n)
                {
                    if (edges.All(e => x[e.Head] - x[e.Tail] >= e.Length))
                        best = Math.Min(best, edges.Sum(e => e.Weight * (x[e.Head] - x[e.Tail])));
                    return;
                }
                for (int v = 0; v <= top; v++)
                {
                    x[k] = v;
                    Try(k + 1);
                }
            }
            Try(0);

            var solver = new NetworkSimplex(n);
            foreach (var e in edges) solver.Add(e.Tail, e.Head, e.Weight, e.Length);
            if (best == long.MaxValue)
            {
                Assert.Throws<InvalidOperationException>(() => solver.Solve());
                impossible++;
                continue;
            }
            var answer = solver.Solve();
            foreach (var e in edges) Assert.True(answer[e.Head] - answer[e.Tail] >= e.Length, $"trial {trial}: {e} not met");
            Assert.Equal(best, edges.Sum(e => e.Weight * (answer[e.Head] - answer[e.Tail])));
            solved++;
        }
        // Both kinds came up.
        Assert.True(solved > 100 && impossible > 5, $"{solved} solved, {impossible} impossible");
    }

    [Fact]
    public void The_accumulator_tree_counts_the_same_crossings_as_every_pair()
    {
        var random = new Seeded(11);
        for (int trial = 0; trial < 300; trial++)
        {
            int above = 1 + random.Next(8), below = 1 + random.Next(8);
            var upper = Enumerable.Range(0, above).OrderBy(_ => random.Next(1000)).ToList();
            var lower = Enumerable.Range(above, below).OrderBy(_ => random.Next(1000)).ToList();
            var down = Enumerable.Range(0, above + below).Select(_ => new List<int>()).ToList();
            int lines = random.Next(16);
            for (int e = 0; e < lines; e++) down[random.Next(above)].Add(above + random.Next(below));
            var pairs = upper.SelectMany(u => down[u].Select(v => (U: upper.IndexOf(u), V: lower.IndexOf(v)))).ToList();
            long brute = 0;
            for (int i = 0; i < pairs.Count; i++)
                for (int j = i + 1; j < pairs.Count; j++)
                    if ((pairs[i].U - pairs[j].U) * (long)(pairs[i].V - pairs[j].V) < 0) brute++;
            Assert.Equal(brute, DiagramLayout.Crossings(upper, lower, down));
        }
    }

    [Fact]
    public void The_exact_one_sided_order_has_no_more_crossings_than_any_order()
    {
        var random = new Seeded(13);
        for (int trial = 0; trial < 150; trial++)
        {
            int size = 2 + random.Next(6), fixedSize = 1 + random.Next(6);
            var fixedRow = Enumerable.Range(size, fixedSize).ToList();
            var row = Enumerable.Range(0, size).ToList();
            var near = Enumerable.Range(0, size + fixedSize).Select(_ => new List<int>()).ToList();
            int lines = random.Next(12);
            for (int e = 0; e < lines; e++) near[random.Next(size)].Add(size + random.Next(fixedSize));
            var laneOf = Enumerable.Repeat(0, size + fixedSize).ToList();
            long CrossingsOf(IReadOnlyList<int> order)
            {
                long sum = 0;
                for (int i = 0; i < order.Count; i++)
                    for (int j = i + 1; j < order.Count; j++)
                        foreach (int a in near[order[i]])
                            foreach (int b in near[order[j]])
                                if (fixedRow.IndexOf(a) > fixedRow.IndexOf(b)) sum++;
                return sum;
            }
            long least = Permutations(row).Min(CrossingsOf);
            var placed = DiagramLayout.OneSided(row, fixedRow, near, laneOf);
            Assert.Equal(row.Order(), placed.Order());
            Assert.Equal(least, CrossingsOf(placed));
        }
    }

    private static IEnumerable<List<int>> Permutations(List<int> items)
    {
        if (items.Count <= 1)
        {
            yield return items.ToList();
            yield break;
        }
        for (int i = 0; i < items.Count; i++)
        {
            var rest = items.Where((_, k) => k != i).ToList();
            foreach (var tail in Permutations(rest)) yield return new List<int> { items[i] }.Concat(tail).ToList();
        }
    }
}
