namespace ClickTrail.Core.Imaging;

public static partial class WebPWriter
{
    /// <summary>The five sets of codes of an area, written into the file as they are made.</summary>
    private sealed class Codes(Bits bits, Counts counts)
    {
        public readonly Code Green = new(bits, counts.Green), Red = new(bits, counts.Red), Blue = new(bits, counts.Blue), Alpha = new(bits, counts.Alpha), Distance = new(bits, counts.Distance);
    }

    /// <summary>Codes for symbols: the more often one is used, the fewer bits it has.</summary>
    private sealed class Code
    {
        private const int Longest = 15;
        private readonly byte[] _length;
        private readonly ushort[] _bits;

        public void Put(Bits bits, int symbol) => bits.Put(_bits[symbol], _length[symbol]);

        /// <summary>Makes the codes and writes their lengths, from which a reader makes the same codes.</summary>
        public Code(Bits bits, int[] counts)
        {
            _length = LengthsFor(counts, Longest);
            int used = 0, first = 0, second = 0;
            for (int s = 0; s < counts.Length; s++)
            {
                if (counts[s] == 0) continue;
                if (used == 0) first = s;
                else if (used == 1) second = s;
                used++;
            }
            if (used <= 2 && first < 256 && second < 256)
            {
                // One or two symbols are simply named.
                bits.Put(1, 1);
                bits.Put(used == 2 ? 1u : 0u, 1);
                bits.Put(first > 1 ? 1u : 0u, 1);
                bits.Put((uint)first, first > 1 ? 8 : 1);
                if (used == 2) bits.Put((uint)second, 8);
            }
            else PutLengths(bits, _length);
            _bits = BitsFor(_length);
            if (used == 1) _length[first] = 0;   // a reader that knows only one symbol needs nothing to tell it
        }

        /// <summary>The bits of each code from the lengths alone, in the order in which they are read.</summary>
        private static ushort[] BitsFor(byte[] lengths)
        {
            Span<int> next = stackalloc int[Longest + 2], of = stackalloc int[Longest + 1];
            of.Clear();
            foreach (byte l in lengths) if (l > 0) of[l]++;
            int code = 0;
            for (int l = 1; l <= Longest; l++) { code = code + (l > 1 ? of[l - 1] : 0) << 1; next[l] = code; }
            var made = new ushort[lengths.Length];
            for (int s = 0; s < lengths.Length; s++)
            {
                int l = lengths[s];
                if (l == 0) continue;
                int c = next[l]++, turned = 0;
                for (int b = 0; b < l; b++) { turned = turned << 1 | c & 1; c >>= 1; }
                made[s] = (ushort)turned;
            }
            return made;
        }

        private static readonly byte[] Order = [17, 18, 0, 1, 2, 3, 4, 5, 16, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];

        /// <summary>The lengths of all codes, themselves in codes: runs of the same length and of nothing are common.</summary>
        private static void PutLengths(Bits bits, byte[] lengths)
        {
            var parts = new List<(byte Symbol, byte Extra)>();
            byte before = 8;
            for (int i = 0; i < lengths.Length;)
            {
                int run = 1;
                while (i + run < lengths.Length && lengths[i + run] == lengths[i]) run++;
                byte value = lengths[i];
                i += run;
                if (value == 0)
                    while (run > 0)
                    {
                        if (run < 3) { for (; run > 0; run--) parts.Add((0, 0)); break; }
                        int some = Math.Min(run, 138);
                        parts.Add(some < 11 ? ((byte)17, (byte)(some - 3)) : ((byte)18, (byte)(some - 11)));
                        run -= some;
                    }
                else
                {
                    if (value != before) { parts.Add((value, 0)); run--; before = value; }
                    while (run > 0)
                    {
                        if (run < 3) { for (; run > 0; run--) parts.Add((value, 0)); break; }
                        int some = Math.Min(run, 6);
                        parts.Add((16, (byte)(some - 3)));
                        run -= some;
                    }
                }
            }
            // Nothing at the end does not have to be said when it is said where the end is.
            int all = parts.Count, saved = 0;
            var counts = new int[19];
            foreach (var (symbol, _) in parts) counts[symbol]++;
            var short_ = LengthsFor(counts, 7);
            while (all > 0 && parts[all - 1].Symbol is 0 or 17 or 18)
            {
                byte symbol = parts[--all].Symbol;
                saved += short_[symbol] + (symbol == 17 ? 3 : symbol == 18 ? 7 : 0);
            }
            bool cut = all > 1 && saved > 12;
            if (cut) { Array.Clear(counts); foreach (var (symbol, _) in parts.Take(all)) counts[symbol]++; short_ = LengthsFor(counts, 7); }
            else all = parts.Count;

            bits.Put(0, 1);
            int named = Order.Length;
            while (named > 4 && short_[Order[named - 1]] == 0) named--;
            bits.Put((uint)(named - 4), 4);
            for (int i = 0; i < named; i++) bits.Put(short_[Order[i]], 3);
            var codes = BitsFor(short_);
            if (counts.Count(c => c > 0) == 1) Array.Clear(short_);
            bits.Put(cut ? 1u : 0u, 1);
            if (cut)
            {
                int pairs = all == 2 ? 1 : System.Numerics.BitOperations.Log2((uint)(all - 2)) / 2 + 1;
                bits.Put((uint)(pairs - 1), 3);
                bits.Put((uint)(all - 2), pairs * 2);
            }
            foreach (var (symbol, extra) in parts.Take(all))
            {
                bits.Put(codes[symbol], short_[symbol]);
                if (symbol >= 16) bits.Put(extra, symbol == 16 ? 2 : symbol == 17 ? 3 : 7);
            }
        }

        /// <summary>The best length for the code of each symbol, none longer than the most that is allowed.</summary>
        internal static byte[] LengthsFor(int[] counts, int most)
        {
            var lengths = new byte[counts.Length];
            var symbols = new List<int>();
            for (int s = 0; s < counts.Length; s++) if (counts[s] > 0) symbols.Add(s);
            if (symbols.Count == 0) return lengths;
            if (symbols.Count == 1) { lengths[symbols[0]] = 1; return lengths; }
            int n = symbols.Count;
            var (order, weight, up, depth) = (new int[n], new long[2 * n - 1], new int[2 * n - 1], new int[2 * n - 1]);
            // When a code gets too long, rare symbols are taken as if they were met more often.
            for (long least = 1; ; least *= 2)
            {
                var keys = new long[n];
                for (int i = 0; i < n; i++) (keys[i], order[i]) = (Math.Max(counts[symbols[i]], least), symbols[i]);
                Array.Sort(keys, order);
                keys.CopyTo(weight, 0);
                int leaf = 0, joined = n;
                for (int made = n; made < 2 * n - 1; made++)
                {
                    int Lightest() => leaf < n && (joined >= made || weight[leaf] <= weight[joined]) ? leaf++ : joined++;
                    int a = Lightest(), b = Lightest();
                    weight[made] = weight[a] + weight[b];
                    up[a] = up[b] = made;
                }
                depth[2 * n - 2] = 0;
                for (int i = 2 * n - 3; i >= 0; i--) depth[i] = depth[up[i]] + 1;
                if (depth.AsSpan(0, n).ToArray().Max() > most) continue;
                for (int i = 0; i < n; i++) lengths[order[i]] = (byte)depth[i];
                return lengths;
            }
        }
    }
}
