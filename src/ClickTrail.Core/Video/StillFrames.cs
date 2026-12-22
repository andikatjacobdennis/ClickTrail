using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace ClickTrail.Core.Video;

/// <summary>
/// Puts frames that repeat the one before into an H.264 video without coding them. The coder is given only the frames
/// that differ; each repeat is then a picture in which every block says "the same as before", a few dozen bytes made
/// here. It is an ordinary frame of the video, so the video keeps its fixed frame rate, and a player shows exactly the
/// picture before it again.
/// <para>
/// Every picture is numbered (frame_num, counted from the last whole picture), so the pictures after a repeat are
/// numbered again; nothing else in them changes. This is only done for video coded in the simple way the coders built
/// into graphics chips use for it: arithmetic coding (CABAC), one picture referred to, shown in the order they are
/// coded. For any other the answer is no, and every frame is coded as usual.
/// </para>
/// </summary>
public static class StillFrames
{
    /// <summary>
    /// Writes the video of <paramref name="piece"/> to <paramref name="output"/> with its frame i shown
    /// <paramref name="times"/>[i] times. False, with nothing written, when the video is coded in a way this cannot do.
    /// </summary>
    public static bool Repeat(string piece, IReadOnlyList<int> times, Stream output)
    {
        var tracks = Mp4Pieces.Read(piece);
        if (tracks.Count != 1 || tracks[0] is not { Handler: "vide", Shown: null } video || video.Count != times.Count || video.Count == 0) return false;
        if (times.Any(t => t < 1) || !video.IsSync(0) || Coding.Read(video.Stsd) is not { } coding) return false;

        int total = times.Sum();
        var offsets = new long[total];
        var sizes = new int[total];
        var durations = new int[total];
        var sync = new bool[total];
        using var data = new MemoryStream();
        int at = 0;
        void Add(ReadOnlySpan<byte> sample, int duration, bool whole)
        {
            (offsets[at], sizes[at], durations[at], sync[at]) = (data.Length, sample.Length, duration, whole);
            data.Write(sample);
            at++;
        }

        using (var file = new FileStream(piece, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            int added = 0; // repeats put in since the last whole picture
            for (int i = 0; i < video.Count; i++)
            {
                var sample = new byte[video.Sizes[i]];
                file.Position = video.Offsets[i];
                file.ReadExactly(sample);
                if (video.IsSync(i)) added = 0;
                if (coding.Renumber(sample, added, video.IsSync(i)) is not { } picture) return false;
                Add(picture.Sample, video.Durations[i], video.IsSync(i));
                for (int r = 1; r < times[i]; r++)
                {
                    added++;
                    Add(coding.Same(picture.Number + r), video.Durations[i], false);
                }
            }
        }
        Mp4Pieces.WritePicture(output, video, data, offsets, sizes, durations, sync);
        return true;
    }

    /// <summary>What must be known of how a video is coded (its sequence and picture parameter sets).</summary>
    private sealed class Coding
    {
        private int _numberBits, _blocks, _pictureSet, _startQuality;
        private bool _filterControl;
        private readonly ConcurrentDictionary<int, byte[]> _same = new();

        public static Coding? Read(byte[] stsd)
        {
            int box = stsd.AsSpan().IndexOf("avcC"u8);
            if (box < 0) return null; // HEVC, say
            try
            {
                int at = box + 4;
                // Samples made of parts with 4-byte lengths, one parameter set of each kind.
                if ((stsd[at + 4] & 3) != 3 || (stsd[at + 5] & 31) != 1) return null;
                int length = BinaryPrimitives.ReadUInt16BigEndian(stsd.AsSpan(at + 6));
                var c = new Coding();
                if (!c.Sequence(new Bits(Unescaped(stsd.AsSpan(at + 8, length))))) return null;
                at += 8 + length;
                if (stsd[at] != 1) return null;
                length = BinaryPrimitives.ReadUInt16BigEndian(stsd.AsSpan(at + 1));
                return c.Picture(new Bits(Unescaped(stsd.AsSpan(at + 3, length)))) ? c : null;
            }
            catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException) { return null; }
        }

        private bool Sequence(Bits b)
        {
            b.Skip(8);
            int profile = b.Take(8);
            b.Skip(16);
            b.Number();
            if (profile == 100)
            {
                // High: ordinary 8-bit colour, no scaling lists.
                if (b.Number() != 1 || b.Number() != 0 || b.Number() != 0 || b.Take(1) != 0 || b.Take(1) != 0) return false;
            }
            else if (profile != 77) return false;
            _numberBits = b.Number() + 4;
            // Shown in the order they are coded, one picture referred to, no gaps in the numbers, whole frames only.
            if (b.Number() != 2 || b.Number() != 1 || b.Take(1) != 0) return false;
            _blocks = (b.Number() + 1) * (b.Number() + 1);
            return b.Take(1) == 1;
        }

        private bool Picture(Bits b)
        {
            b.Skip(8);
            _pictureSet = b.Number();
            b.Number();
            // Arithmetic coding; one group of slices; one picture referred to; no weights.
            if (b.Take(1) != 1 || b.Take(1) != 0 || b.Number() != 0) return false;
            if (b.Number() != 0) return false;
            b.Number();
            if (b.Take(3) != 0) return false;
            _startQuality = 26 + b.Signed();
            b.Signed();
            b.Signed();
            _filterControl = b.Take(1) == 1;
            b.Skip(1);
            return b.Take(1) == 0; // no spare copies of slices
        }

        /// <summary>
        /// The sample with its picture numbered <paramref name="added"/> later, and that number; null when it holds
        /// something that is not understood.
        /// </summary>
        public (byte[] Sample, int Number)? Renumber(byte[] sample, int added, bool whole)
        {
            int number = -1;
            var made = added == 0 ? null : new MemoryStream(sample.Length + 16);
            Span<byte> size = stackalloc byte[4];
            for (int at = 0; at < sample.Length;)
            {
                if (at + 5 > sample.Length) return null;
                int length = BinaryPrimitives.ReadInt32BigEndian(sample.AsSpan(at));
                if (length < 1 || length > sample.Length - at - 4) return null;
                var part = sample.AsSpan(at + 4, length);
                at += 4 + length;
                int type = part[0] & 31;
                if (type is 1 or 5)
                {
                    // Every picture must be one the next refers to, or the numbers would run differently.
                    if ((part[0] & 0x60) == 0 || type == 5 != whole) return null;
                    var bytes = Unescaped(part);
                    var b = new Bits(bytes);
                    b.Skip(8);
                    b.Number();
                    int slice = b.Number() % 5;
                    if (slice != 0 && slice != 2 || b.Number() != _pictureSet) return null; // only P and I slices
                    int place = b.At, was = b.Take(_numberBits), now = (was + added) & ((1 << _numberBits) - 1);
                    if (number >= 0 && number != now) return null;
                    number = now;
                    if (made is not null)
                    {
                        Bits.Put(bytes, place, _numberBits, now);
                        Part(made, bytes);
                        continue;
                    }
                }
                else if (type is not (6 or 9 or 12)) return null; // notes, picture marks and padding are kept as they are
                if (made is not null)
                {
                    BinaryPrimitives.WriteInt32BigEndian(size, length);
                    made.Write(size);
                    made.Write(part);
                }
            }
            return number < 0 ? null : (made?.ToArray() ?? sample, number);
        }

        /// <summary>The picture before again, as picture <paramref name="number"/>.</summary>
        public byte[] Same(int number) => _same.GetOrAdd(number & ((1 << _numberBits) - 1), n =>
        {
            var b = new BitWriter();
            b.Put(0x21, 8);            // a slice of a picture the next one refers to
            b.Number(0);               // from the first block
            b.Number(5);               // every slice of the picture is a P slice
            b.Number(_pictureSet);
            b.Put(n, _numberBits);
            b.Put(0, 1);               // the usual number of pictures to refer to,
            b.Put(0, 1);               // in the usual order,
            b.Put(0, 1);               // kept in the usual way
            b.Number(0);               // the first table of starting chances
            b.Signed(SameQuality - _startQuality);
            if (_filterControl) b.Number(1); // no smoothing between blocks
            b.AlignWithOnes();
            SameBlocks(b, _blocks);
            using var made = new MemoryStream();
            made.Write(new byte[] { 0, 0, 0, 2, 9, 0x30 }); // the mark that starts a picture (P slices)
            Part(made, b.ToArray());
            return made.ToArray();
        });

        /// <summary>At this quality number "the same" starts out as very likely, so it takes the fewest bytes. No picture is coded with it.</summary>
        private const int SameQuality = 51;

        /// <summary>
        /// Every block skipped, in arithmetic coding (H.264, 9.3.4). Each block is two choices: "skipped", with the one
        /// set of chances used while the blocks beside it are skipped too, and "not the last", which has fixed chances.
        /// "Skipped" is the likelier choice from the start, so its chances only ever get better.
        /// </summary>
        private static void SameBlocks(BitWriter b, int blocks)
        {
            int state = Math.Clamp((23 * SameQuality >> 4) + 33, 1, 126) - 64;
            int low = 0, range = 510, waiting = 0;
            bool first = true;
            void Bit(int v)
            {
                if (first) first = false;
                else b.Put(v, 1);
                for (; waiting > 0; waiting--) b.Put(1 - v, 1);
            }
            void Settle()
            {
                while (range < 256)
                {
                    if (low < 256) Bit(0);
                    else if (low >= 512) { low -= 512; Bit(1); }
                    else { low -= 256; waiting++; }
                    range <<= 1;
                    low <<= 1;
                }
            }
            for (int block = 0; block < blocks; block++)
            {
                range -= Unlikely[(state - FirstState) * 4 + (range >> 6 & 3)];
                state = Math.Min(state + 1, 62);
                Settle();
                range -= 2;
                if (block < blocks - 1) { Settle(); continue; }
                low += range;
                range = 2;
                Settle();
                Bit(low >> 9 & 1);
                b.Put(low >> 7 & 3 | 1, 2); // its last bit also ends the slice
            }
            b.AlignWithZeros();
        }

        private const int FirstState = 42;

        /// <summary>The share of the range the unlikely choice has, for states 42 to 62 (H.264, table 9-44).</summary>
        private static ReadOnlySpan<byte> Unlikely =>
        [
            16, 20, 23, 27, 15, 19, 22, 25, 14, 18, 21, 24, 14, 17, 20, 23, 13, 16, 19, 22, 12, 15, 18, 21, 12, 14, 17, 20,
            11, 14, 16, 19, 11, 13, 15, 18, 10, 12, 15, 17, 10, 12, 14, 16, 9, 11, 13, 15, 9, 11, 12, 14, 8, 10, 12, 14,
            8, 9, 11, 13, 7, 9, 11, 12, 7, 9, 10, 12, 7, 8, 10, 11, 6, 8, 9, 11, 6, 7, 9, 10, 6, 7, 8, 9,
        ];
    }

    /// <summary>A part's bytes without the 3s put in to keep it from looking like the start of another.</summary>
    private static byte[] Unescaped(ReadOnlySpan<byte> part)
    {
        var plain = new byte[part.Length];
        int n = 0, zeros = 0;
        foreach (var v in part)
        {
            if (zeros >= 2 && v == 3) { zeros = 0; continue; }
            plain[n++] = v;
            zeros = v == 0 ? zeros + 1 : 0;
        }
        return plain[..n];
    }

    /// <summary>Writes a part with its length, the 3s put in.</summary>
    private static void Part(MemoryStream output, byte[] plain)
    {
        long start = output.Length;
        output.Write(stackalloc byte[4]);
        int zeros = 0;
        foreach (var v in plain)
        {
            if (zeros == 2 && v <= 3) { output.WriteByte(3); zeros = 0; }
            output.WriteByte(v);
            zeros = v == 0 ? zeros + 1 : 0;
        }
        if (plain[^1] == 0) output.WriteByte(3);
        long end = output.Length;
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(size, (int)(end - start - 4));
        output.Position = start;
        output.Write(size);
        output.Position = end;
    }

    /// <summary>Reads bits, and the numbers written in as few bits as they need (Exp-Golomb).</summary>
    private sealed class Bits(byte[] bytes)
    {
        public int At { get; private set; }
        public void Skip(int count) => At += count;

        public int Take(int count)
        {
            int v = 0;
            for (; count > 0; count--, At++) v = v << 1 | bytes[At >> 3] >> (7 - (At & 7)) & 1;
            return v;
        }

        public int Number()
        {
            int zeros = 0;
            while (Take(1) == 0)
                if (++zeros > 30) throw new ArgumentOutOfRangeException(nameof(bytes));
            return (1 << zeros) - 1 + Take(zeros);
        }

        public int Signed()
        {
            int k = Number();
            return (k & 1) == 1 ? (k + 1) / 2 : -(k / 2);
        }

        public static void Put(byte[] bytes, int at, int count, int value)
        {
            for (int i = 0; i < count; i++, at++)
            {
                int mask = 1 << (7 - (at & 7));
                if ((value >> (count - 1 - i) & 1) == 1) bytes[at >> 3] |= (byte)mask;
                else bytes[at >> 3] &= (byte)~mask;
            }
        }
    }

    private sealed class BitWriter
    {
        private readonly List<byte> _bytes = new();
        private int _count;

        public void Put(int value, int count)
        {
            for (int i = count - 1; i >= 0; i--, _count++)
            {
                if ((_count & 7) == 0) _bytes.Add(0);
                if ((value >> i & 1) == 1) _bytes[^1] |= (byte)(1 << (7 - (_count & 7)));
            }
        }

        public void Number(int v)
        {
            int bits = 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)v + 1);
            Put(0, bits - 1);
            Put(v + 1, bits);
        }

        public void Signed(int v) => Number(v > 0 ? 2 * v - 1 : -2 * v);
        public void AlignWithOnes() { while ((_count & 7) != 0) Put(1, 1); }
        public void AlignWithZeros() { while ((_count & 7) != 0) Put(0, 1); }
        public byte[] ToArray() => _bytes.ToArray();
    }
}
