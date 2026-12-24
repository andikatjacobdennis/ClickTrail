using System.Numerics;

namespace ClickTrail.Core.Imaging;

public static partial class WebPWriter
{
    private const int LengthCodes = 24, DistanceCodes = 40, MostLength = 4096, Neighbours = 120, MostDistance = (1 << 20) - Neighbours, MostStored = 10;

    /// <summary>
    /// Writes a picture as pixels and repeats of what came before. The parts of a picture that serve another one (its colours, its guesses) are written
    /// the same way, only without areas of their own.
    /// </summary>
    private static void PutPicture(Bits bits, uint[] px, int width, int height, bool whole, CancellationToken ct)
    {
        var repeats = new Repeats(px, width, ct);
        repeats.Greedy();
        int stored = whole ? BestStore(px, repeats) : 0;
        if (whole)
        {
            // The first way through gives the prices of everything; with them the cheapest way is found.
            repeats.Cheapest(new Prices(Counted(px, width, repeats, stored)), stored, ct);
            stored = BestStore(px, repeats);
        }

        bits.Put(stored > 0 ? 1u : 0u, 1);
        if (stored > 0) bits.Put((uint)stored, 4);
        var areas = whole ? Areas.Found(px, width, height, repeats, stored, ct) : new Areas(9, [0], [Counted(px, width, repeats, stored)]);
        if (whole)
        {
            bits.Put(areas.Counts.Length > 1 ? 1u : 0u, 1);
            if (areas.Counts.Length > 1)
            {
                bits.Put((uint)(areas.Size - 2), 3);
                int across = width + (1 << areas.Size) - 1 >> areas.Size;
                PutPicture(bits, Array.ConvertAll(areas.Of, a => 0xFF000000 | (uint)a << 8), across, areas.Of.Length / across, whole: false, ct);
            }
        }
        var codes = Array.ConvertAll(areas.Counts, c => new Codes(bits, c));

        var store = stored > 0 ? new uint[1 << stored] : [];
        int tiles = width + (1 << areas.Size) - 1 >> areas.Size;
        for (int i = 0; i < px.Length;)
        {
            var code = codes.Length == 1 ? codes[0] : codes[areas.Of[(i / width >> areas.Size) * tiles + (i % width >> areas.Size)]];
            int length = repeats.Length[i];
            if (length == 0)
            {
                uint p = px[i++];
                if (stored > 0)
                {
                    int place = Place(p, stored);
                    if (store[place] == p) { code.Green.Put(bits, 256 + LengthCodes + place); continue; }
                    store[place] = p;
                }
                code.Green.Put(bits, (int)(p >> 8 & 0xFF));
                code.Red.Put(bits, (int)(p >> 16 & 0xFF));
                code.Blue.Put(bits, (int)(p & 0xFF));
                code.Alpha.Put(bits, (int)(p >> 24));
                continue;
            }
            var (symbol, more, extra) = Prefix(length);
            code.Green.Put(bits, 256 + symbol);
            if (more > 0) bits.Put(extra, more);
            (symbol, more, extra) = Prefix(repeats.Code[i]);
            code.Distance.Put(bits, symbol);
            if (more > 0) bits.Put(extra, more);
            if (stored > 0) for (int k = i; k < i + length; k++) store[Place(px[k], stored)] = px[k];
            i += length;
        }
    }

    /// <summary>Where a colour lies in the store of colours met lately.</summary>
    private static int Place(uint colour, int stored) => (int)(0x1E35A7BDu * colour >> 32 - stored);

    /// <summary>A length or distance as the symbol that stands for its size, and the bits that say which of that size it is.</summary>
    private static (int Symbol, int More, uint Extra) Prefix(int value)
    {
        uint v = (uint)value - 1;
        if (v < 4) return ((int)v, 0, 0);
        int high = BitOperations.Log2(v), more = high - 1;
        return (2 * high + (int)(v >> more & 1), more, v & (1u << more) - 1);
    }

    /// <summary>How often each symbol is used.</summary>
    internal sealed class Counts(int stored)
    {
        public readonly int[] Green = new int[256 + LengthCodes + (stored > 0 ? 1 << stored : 0)], Red = new int[256], Blue = new int[256], Alpha = new int[256], Distance = new int[DistanceCodes];

        public IEnumerable<int[]> All => [Green, Red, Blue, Alpha, Distance];

        public void Pixel(uint p)
        {
            Green[p >> 8 & 0xFF]++;
            Red[p >> 16 & 0xFF]++;
            Blue[p & 0xFF]++;
            Alpha[p >> 24]++;
        }

        public void Copy(int length, int code)
        {
            Green[256 + Prefix(length).Symbol]++;
            Distance[Prefix(code).Symbol]++;
        }
    }

    private static Counts Counted(uint[] px, int width, Repeats repeats, int stored) => Counted(px, width, repeats, stored, 31, [0], 1)[0];

    /// <summary>The symbols of each area of the picture.</summary>
    private static Counts[] Counted(uint[] px, int width, Repeats repeats, int stored, int size, int[] of, int areas)
    {
        var counts = new Counts[areas];
        for (int i = 0; i < areas; i++) counts[i] = new Counts(stored);
        var store = stored > 0 ? new uint[1 << stored] : [];
        int tiles = size >= 31 ? 1 : width + (1 << size) - 1 >> size;
        for (int i = 0; i < px.Length;)
        {
            var c = areas == 1 ? counts[0] : counts[of[(i / width >> size) * tiles + (i % width >> size)]];
            int length = repeats.Length[i];
            if (length > 0)
            {
                c.Copy(length, repeats.Code[i]);
                if (stored > 0) for (int k = i; k < i + length; k++) store[Place(px[k], stored)] = px[k];
                i += length;
                continue;
            }
            uint p = px[i++];
            if (stored > 0)
            {
                int place = Place(p, stored);
                if (store[place] == p) { c.Green[256 + LengthCodes + place]++; continue; }
                store[place] = p;
            }
            c.Pixel(p);
        }
        return counts;
    }

    /// <summary>The size of the colour store with which the picture gets shortest: 0 for none, otherwise the number of bits.</summary>
    private static int BestStore(uint[] px, Repeats repeats)
    {
        var counts = new Counts[MostStored + 1];
        var stores = new uint[MostStored + 1][];
        for (int b = 0; b <= MostStored; b++) (counts[b], stores[b]) = (new Counts(b), new uint[1 << b]);
        uint last = 0;
        bool known = false;
        for (int i = 0; i < px.Length;)
        {
            int length = repeats.Length[i];
            if (length > 0)
            {
                counts[0].Copy(length, repeats.Code[i]);
                for (int k = i; k < i + length; k++)
                {
                    uint q = px[k];
                    if (known && q == last) continue;
                    (last, known) = (q, true);
                    uint far = 0x1E35A7BDu * q;
                    for (int b = 1; b <= MostStored; b++) stores[b][far >> 32 - b] = q;
                }
                i += length;
                continue;
            }
            uint p = px[i++], hash = 0x1E35A7BDu * p;
            counts[0].Pixel(p);
            for (int b = 1; b <= MostStored; b++)
            {
                uint place = hash >> 32 - b;
                if (stores[b][place] == p) counts[b].Green[256 + LengthCodes + place]++;
                else { stores[b][place] = p; counts[b].Pixel(p); }
            }
            (last, known) = (p, true);
        }
        int best = 0;
        double least = double.MaxValue;
        for (int b = 0; b <= MostStored; b++)
        {
            if (b > 0) for (int s = 256; s < 256 + LengthCodes; s++) counts[b].Green[s] = counts[0].Green[s];
            double cost = Size(counts[b].Green) + Size(counts[b].Red) + Size(counts[b].Blue) + Size(counts[b].Alpha);
            if (cost < least) (least, best) = (cost, b);
        }
        return best;
    }

    // ------------------------------------------------------------------ what symbols cost

    private static readonly float[] Logs = Enumerable.Range(0, 1 << 14).Select(v => v < 2 ? 0 : v * Log2(v)).ToArray();

    private static float VLog(int v) => v < Logs.Length ? Logs[v] : v * Log2(v);

    /// <summary>About how many bits symbols with these counts take, their codes included.</summary>
    internal static double Size(int[] counts)
    {
        long all = 0;
        double sum = 0;
        int used = 0, runs = 0;
        bool zero = true;
        foreach (int c in counts)
        {
            if (c == 0) { if (!zero) runs++; zero = true; continue; }
            zero = false;
            used++;
            all += c;
            sum += VLog(c);
        }
        if (used <= 1) return used == 0 ? 4 : 11;
        return all * Math.Log2(all) - sum + 24 + 3.2 * used + 4 * runs;
    }

    /// <summary>The size of two sets of counts put together.</summary>
    private static double Size(int[] a, int[] b)
    {
        long all = 0;
        double sum = 0;
        int used = 0, runs = 0;
        bool zero = true;
        for (int i = 0; i < a.Length; i++)
        {
            int c = a[i] + b[i];
            if (c == 0) { if (!zero) runs++; zero = true; continue; }
            zero = false;
            used++;
            all += c;
            sum += VLog(c);
        }
        if (used <= 1) return used == 0 ? 4 : 11;
        return all * Math.Log2(all) - sum + 24 + 3.2 * used + 4 * runs;
    }

    /// <summary>The price in bits of each symbol, from how often they were used.</summary>
    private sealed class Prices(Counts counts)
    {
        public readonly float[] Green = Of(counts.Green), Red = Of(counts.Red), Blue = Of(counts.Blue), Alpha = Of(counts.Alpha), Distance = Of(counts.Distance);

        private static float[] Of(int[] counts)
        {
            long all = counts.Sum(c => (long)c);
            float whole = all == 0 ? 0 : Log2(all);
            return Array.ConvertAll(counts, c => c == 0 ? whole + 2 : whole - Log2(c));
        }
    }

    // ------------------------------------------------------------------ areas

    /// <summary>
    /// Text, a photo and an empty background use other symbols. Tiles of the picture that are alike share one set of codes; <see cref="Of"/> says which set
    /// each tile (2 to the power of <see cref="Size"/> pixels wide) has.
    /// </summary>
    private sealed record Areas(int Size, int[] Of, Counts[] Counts)
    {
        private const int MostTiles = 150;

        public static Areas Found(uint[] px, int width, int height, Repeats repeats, int stored, CancellationToken ct)
        {
            int size = 4, across, down;
            while (true)
            {
                (across, down) = (width + (1 << size) - 1 >> size, height + (1 << size) - 1 >> size);
                if (across * down <= MostTiles || size == 9) break;
                size++;
            }
            int tiles = across * down;
            var one = new Areas(size, new int[tiles], [Counted(px, width, repeats, stored)]);
            if (tiles < 2 || tiles > 4 * MostTiles) return one;

            var counts = Counted(px, width, repeats, stored, size, Enumerable.Range(0, tiles).ToArray(), tiles);
            var alone = Array.ConvertAll(counts, Total);
            var of = Enumerable.Range(0, tiles).ToArray();
            var living = Enumerable.Range(0, tiles).Where(t => counts[t].Green.Any(c => c > 0)).ToList();
            foreach (int empty in Enumerable.Range(0, tiles).Except(living).ToList()) of[empty] = living[0];

            // What two tiles would save together; the pair that saves most is put together, until no pair saves anything.
            var saved = new double[tiles, tiles];
            void Look(int a, int b) => saved[Math.Min(a, b), Math.Max(a, b)] = alone[a] + alone[b] - Total(counts[a], counts[b]);
            Parallel.For(0, living.Count, new ParallelOptions { CancellationToken = ct }, i => { for (int j = i + 1; j < living.Count; j++) Look(living[i], living[j]); });
            while (living.Count > 1)
            {
                double most = 0;
                int a = -1, b = -1;
                for (int i = 0; i < living.Count; i++)
                    for (int j = i + 1; j < living.Count; j++)
                        if (saved[living[i], living[j]] > most) (most, a, b) = (saved[living[i], living[j]], living[i], living[j]);
                if (a < 0) break;
                foreach (var (into, from) in counts[a].All.Zip(counts[b].All)) for (int s = 0; s < into.Length; s++) into[s] += from[s];
                alone[a] = Total(counts[a]);
                living.Remove(b);
                for (int t = 0; t < tiles; t++) if (of[t] == b) of[t] = a;
                foreach (int other in living) if (other != a) Look(a, other);
            }
            if (living.Count == 1) return one;
            var number = living.Select((t, i) => (t, i)).ToDictionary(x => x.t, x => x.i);
            var made = new Areas(size, Array.ConvertAll(of, t => number[t]), living.Select(t => counts[t]).ToArray());
            // The list of areas has its own price.
            return living.Sum(t => alone[t]) + tiles * Math.Log2(living.Count) + 60 < Total(one.Counts[0]) ? made : one;
        }

        private static double Total(Counts c) => WebPWriter.Size(c.Green) + WebPWriter.Size(c.Red) + WebPWriter.Size(c.Blue) + WebPWriter.Size(c.Alpha) + WebPWriter.Size(c.Distance);
        private static double Total(Counts a, Counts b) =>
            WebPWriter.Size(a.Green, b.Green) + WebPWriter.Size(a.Red, b.Red) + WebPWriter.Size(a.Blue, b.Blue) + WebPWriter.Size(a.Alpha, b.Alpha) + WebPWriter.Size(a.Distance, b.Distance);
    }
}
