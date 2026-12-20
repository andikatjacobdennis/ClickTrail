using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Uml;

/// <summary>
/// The search for layer orders with fewer crossings (<see cref="DiagramLayout.Searched"/>), proved on layered graphs
/// made at random: it never returns more crossings than it was given, keeps every box in its layer and the lanes in
/// order, and gives the same order every time for the same graph.
/// </summary>
public sealed class OrderSearchTests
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
    public void The_search_never_adds_crossings_keeps_every_box_and_lane_and_repeats_itself()
    {
        var random = new Seeded(19);
        int fewer = 0;
        for (int trial = 0; trial < 60; trial++)
        {
            // Layers of points, each joined to some in the next layer, in two lanes.
            int layerCount = 3 + random.Next(5);
            var layers = new List<List<int>>();
            int total = 0;
            for (int l = 0; l < layerCount; l++)
            {
                int width = 2 + random.Next(7);
                layers.Add(Enumerable.Range(total, width).ToList());
                total += width;
            }
            var up = Enumerable.Range(0, total).Select(_ => new List<int>()).ToList();
            var down = Enumerable.Range(0, total).Select(_ => new List<int>()).ToList();
            for (int l = 0; l + 1 < layerCount; l++)
                foreach (int v in layers[l])
                    for (int e = random.Next(3); e > 0; e--)
                    {
                        int w = layers[l + 1][random.Next(layers[l + 1].Count)];
                        down[v].Add(w);
                        up[w].Add(v);
                    }
            var laneOf = Enumerable.Range(0, total).Select(_ => random.Next(2)).ToList();
            for (int l = 0; l < layerCount; l++) layers[l] = layers[l].OrderBy(v => laneOf[v]).ThenBy(_ => random.Next(1000)).ToList();
            var start = DiagramLayout.Order(layers, up, down, laneOf);
            long before = DiagramLayout.Crossings(start, down);
            var evolved = DiagramLayout.Searched(start.Select(r => r.ToList()).ToList(), up, down, laneOf);
            long after = DiagramLayout.Crossings(evolved, down);
            Assert.True(after <= before, $"trial {trial}: {before} crossings became {after}");
            if (after < before) fewer++;
            for (int l = 0; l < layerCount; l++)
            {
                Assert.Equal(start[l].Order(), evolved[l].Order());
                // Lanes stay in order within each layer.
                Assert.Equal(evolved[l].Select(v => laneOf[v]).Order(), evolved[l].Select(v => laneOf[v]));
            }
            // The same graph, the same order: no clock and no shared random numbers.
            var again = DiagramLayout.Searched(start.Select(r => r.ToList()).ToList(), up, down, laneOf);
            Assert.True(evolved.Zip(again).All(p => p.First.SequenceEqual(p.Second)), $"trial {trial}: a second run differs");
        }
        // The search found fewer crossings than the sweeps in some trials.
        Assert.True(fewer > 0, "never fewer crossings than the sweeps");
    }
}
