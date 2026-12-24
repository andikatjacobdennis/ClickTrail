using System.Runtime.InteropServices;

namespace ClickTrail.Core.Imaging;

public static partial class WebPWriter
{
    /// <summary>
    /// How a picture is made of single pixels and of repeats of earlier ones. <see cref="Length"/> says at the first pixel of each repeat how long it is (0: a
    /// single pixel), <see cref="Code"/> how far back its pattern is, as the format counts it: places near the pixel, also in the rows above, have the smallest numbers.
    /// </summary>
    private sealed class Repeats
    {
        /// <summary>A repeat this long is taken at once, and no better one is looked for.</summary>
        private const int LongEnough = 192;
        private const int Tries = 40;

        private readonly uint[] _px;
        private readonly int _width;
        private readonly ushort[] _run, _above, _found;
        private readonly int[] _back;
        public readonly ushort[] Length;
        public readonly int[] Code;

        public Repeats(uint[] px, int width, CancellationToken ct)
        {
            (_px, _width) = (px, width);
            int n = px.Length;
            (_run, _above, _found, _back) = (new ushort[n], new ushort[n], new ushort[n], new int[n]);
            (Length, Code) = (new ushort[n], new int[n]);

            // From each pixel on: how many have its colour, and how many are like those one row above.
            _run[n - 1] = 1;
            _above[n - 1] = (ushort)(n - 1 >= width && px[n - 1] == px[n - 1 - width] ? 1 : 0);
            for (int i = n - 2; i >= 0; i--)
            {
                _run[i] = px[i] == px[i + 1] ? (ushort)Math.Min(MostLength, _run[i + 1] + 1) : (ushort)1;
                if (i >= width && px[i] == px[i - width]) _above[i] = (ushort)Math.Min(MostLength, _above[i + 1] + 1);
            }
            Find(ct);
        }

        /// <summary>The longest repeat at each pixel, looked for among earlier places that begin alike.</summary>
        private void Find(CancellationToken ct)
        {
            var px = _px;
            int n = px.Length, bits = Math.Clamp(System.Numerics.BitOperations.Log2((uint)n), 8, 17);
            var last = new int[1 << bits];
            Array.Fill(last, -1);
            var before = new int[n];
            for (int i = 0; i < n - 1; i++)
            {
                if ((i & 0xFFFF) == 0) ct.ThrowIfCancellationRequested();
                // In a stretch of one colour, only places with as much of it still to come are worth a look.
                uint next = _run[i] > 1 ? _run[i] * 0x85EBCA6Bu : px[i + 1] * 0xC2B2AE35u + 1;
                int hash = (int)((px[i] * 0x9E3779B1u ^ next) * 0x27D4EB2Fu >> 32 - bits);
                int most = Math.Min(MostLength, n - i), best = 0, back = 0;

                // What went on at the pixel before goes on here.
                if (i > 0 && _found[i - 1] > 1) (best, back) = (_found[i - 1] - 1, _back[i - 1]);
                int near = Math.Max(i > 0 && px[i] == px[i - 1] ? _run[i] : 0, _above[i]);
                if (Math.Max(best, near) < Math.Min(LongEnough, most))
                {
                    int candidate = last[hash], oldest = Math.Max(0, i - MostDistance);
                    for (int tries = Tries; candidate >= oldest && tries > 0; tries--, candidate = before[candidate])
                    {
                        if (best > 0 && (best >= most || px[candidate + best] != px[i + best])) continue;
                        int length = Alike(candidate, i, most);
                        if (length <= best) continue;
                        (best, back) = (length, i - candidate);
                        if (best >= LongEnough || best == most) break;
                    }
                }
                before[i] = last[hash];
                last[hash] = i;
                (_found[i], _back[i]) = ((ushort)best, back);
            }
        }

        private int Alike(int a, int b, int most) =>
            MemoryExtensions.CommonPrefixLength(MemoryMarshal.CreateReadOnlySpan(ref _px[a], most), MemoryMarshal.CreateReadOnlySpan(ref _px[b], most));

        /// <summary>A distance as the format counts it: the 120 places nearest to the pixel first, whatever row they are in.</summary>
        private int CodeOf(int back)
        {
            int rows = back / _width, left = back - rows * _width;
            if (rows < 8 && left <= 8 && Near[rows * 16 + left + 7] is var a and > 0) return a;
            if (rows < 7 && _width - left <= 7 && Near[(rows + 1) * 16 + left - _width + 7] is var b and > 0) return b;
            return back + Neighbours;
        }

        /// <summary>The numbers of the near places, by row above and by column from 7 to the right to 8 to the left: the nearer, the smaller.</summary>
        private static readonly byte[] Near = NearPlaces();

        private static byte[] NearPlaces()
        {
            var numbers = new byte[8 * 16];
            byte number = 1;
            foreach (var (x, y) in Enumerable.Range(0, 8).SelectMany(y => Enumerable.Range(-7, 16).Select(x => (x, y))).Where(p => p.y > 0 || p.x > 0)
                         .OrderBy(p => p.x * p.x + p.y * p.y).ThenBy(p => Math.Abs(p.x)).ThenByDescending(p => p.x))
                numbers[y * 16 + x + 7] = number++;
            return numbers;
        }

        /// <summary>A first way through: always the longest repeat, unless the next pixel begins a clearly longer one.</summary>
        public void Greedy()
        {
            int n = _px.Length;
            for (int i = 0; i < n;)
            {
                var (length, code) = Best(i);
                if (length > 0 && length < 32 && i + 1 < n && Best(i + 1).Length > length + 1) length = 0;
                Length[i] = (ushort)length;
                Code[i] = code;
                i += Math.Max(1, length);
            }
        }

        private (int Length, int Code) Best(int i)
        {
            int run = i > 0 && _px[i] == _px[i - 1] ? _run[i] : 0, above = _above[i], found = _found[i];
            if (run >= above && run >= found - 1 && run > 1) return (run, CodeOf(1));
            if (above >= found - 1 && above > 1) return (above, CodeOf(_width));
            if (found < 2) return default;
            int code = CodeOf(_back[i]);
            return found >= (code <= Neighbours ? 2 : 4) ? (found, code) : default;
        }

        /// <summary>The way through that takes the fewest bits at the given prices: for each pixel, the cheapest way to get there is kept.</summary>
        public void Cheapest(Prices prices, int stored, CancellationToken ct)
        {
            const int Ring = 2 * MostLength, Mask = Ring - 1;
            var px = _px;
            int n = px.Length;
            var cost = new double[Ring];
            Array.Fill(cost, double.MaxValue);
            cost[0] = 0;
            var (came, way) = (new ushort[n + 1], new int[n + 1]);

            // For each symbol of a length the longest repeat it can stand for: shorter ones cost the same.
            var longest = new int[LengthCodes];
            var lengthPrice = new float[LengthCodes];
            for (int l = 1; l <= MostLength; l++) longest[Prefix(l).Symbol] = l;
            for (int s = 0; s < LengthCodes; s++) lengthPrice[s] = prices.Green[256 + s] + Prefix(longest[s]).More;
            float Far(int code) { var (symbol, more, _) = Prefix(code); return prices.Distance[symbol] + more; }
            int beside = CodeOf(1), over = CodeOf(_width);
            float farBeside = Far(beside), farOver = Far(over);
            var store = stored > 0 ? new uint[1 << stored] : [];

            void Reach(int i, double from, int length, int code, float far)
            {
                if (length < 2) return;
                int last = Prefix(length).Symbol;
                double start = from + far;
                for (int s = 1; s <= last; s++)
                {
                    int l = s == last ? length : longest[s];
                    double price = start + lengthPrice[s];
                    ref double there = ref cost[i + l & Mask];
                    if (price < there) (there, came[i + l], way[i + l]) = (price, (ushort)l, code);
                }
            }

            int stop = 0;   // up to here a long repeat covers everything
            for (int i = 0; i < n; i++)
            {
                if ((i & 0xFFFF) == 0) ct.ThrowIfCancellationRequested();
                double here = cost[i & Mask];
                cost[i & Mask] = double.MaxValue;   // the place is used again one round later
                uint p = px[i];
                float single = 0;
                bool kept = false;
                if (stored > 0)
                {
                    int place = Place(p, stored);
                    if (store[place] == p) (kept, single) = (true, prices.Green[256 + LengthCodes + place]);
                    else store[place] = p;
                }
                if (i < stop || here == double.MaxValue) continue;
                if (!kept) single = prices.Green[p >> 8 & 0xFF] + prices.Red[p >> 16 & 0xFF] + prices.Blue[p & 0xFF] + prices.Alpha[p >> 24];
                ref double after = ref cost[i + 1 & Mask];
                if (here + single < after) (after, came[i + 1], way[i + 1]) = (here + single, 0, 0);

                int run = i > 0 && p == px[i - 1] ? _run[i] : 0, above = _above[i], found = _found[i];
                Reach(i, here, run, beside, farBeside);
                Reach(i, here, above, over, farOver);
                if (found > 1)
                {
                    int code = CodeOf(_back[i]);
                    if (code != beside && code != over) Reach(i, here, found, code, Far(code));
                }
                int most = Math.Max(run, Math.Max(above, found));
                if (most >= LongEnough) stop = i + most;
            }

            Array.Clear(Length);
            for (int at = n; at > 0;)
            {
                int length = came[at], start = at - Math.Max(1, length);
                (Length[start], Code[start]) = ((ushort)length, way[at]);
                at = start;
            }
        }
    }
}
