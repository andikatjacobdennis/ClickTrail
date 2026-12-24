using System.Buffers.Binary;
using System.Numerics;

namespace ClickTrail.Core.Imaging;

/// <summary>
/// Writes pictures in the lossless form of WebP: every pixel stays as it is, in less room than PNG needs. The system only reads this format, so this is
/// a writer of our own, made after the description of the format (RFC 9649). Several ways to pack a picture are tried and the shortest result is kept:
/// screenshots with few colours, screenshots with soft letters, and photos each need another one.
/// </summary>
public static partial class WebPWriter
{
    /// <summary>The format has no room for larger pictures.</summary>
    public const int MostSide = 16_383;

    /// <summary>Packs a picture.</summary>
    /// <param name="pixels">One number for each pixel, row after row: alpha, red, green, blue, from the highest byte down.</param>
    public static byte[] Write(uint[] pixels, int width, int height, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, MostSide);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, MostSide);
        if (pixels.Length != width * height) throw new ArgumentException("The picture does not have as many pixels as its size says.", nameof(pixels));

        var ways = Palette(pixels) is { } colours ? new Func<Bits>[] { () => WithPalette(pixels, colours, width, height, ct) }
            : [() => AsIs(pixels, width, height, green: false, ct), () => AsIs(pixels, width, height, green: true, ct), () => Predicted(pixels, width, height, ct)];
        var made = new Bits[ways.Length];
        // Every way needs about 30 bytes for each pixel while it works: very large pictures are tried one way after another.
        Parallel.For(0, ways.Length, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = pixels.Length > 6_000_000 ? 1 : ways.Length }, i => made[i] = ways[i]());
        return Wrapped(made.MinBy(m => m.Bytes)!);
    }

    private static byte[] Wrapped(Bits data)
    {
        var packed = data.ToArray();
        int padded = packed.Length + (packed.Length & 1);
        var file = new byte[20 + padded];
        "RIFF"u8.CopyTo(file);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), 12 + padded);
        "WEBPVP8L"u8.CopyTo(file.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(16), packed.Length);
        packed.CopyTo(file, 20);
        return file;
    }

    private static Bits Begun(uint[] pixels, int width, int height)
    {
        var bits = new Bits(pixels.Length / 2 + 256);
        bits.Put(0x2F, 8);
        bits.Put((uint)(width - 1), 14);
        bits.Put((uint)(height - 1), 14);
        bits.Put(Array.Exists(pixels, p => p >> 24 != 255) ? 1u : 0u, 1);
        bits.Put(0, 3);
        return bits;
    }

    // ------------------------------------------------------------------ ways to change the pixels before they are packed

    private const uint PredictorKind = 0, GreenKind = 2, PaletteKind = 3;

    private static void Kind(Bits bits, uint kind) { bits.Put(1, 1); bits.Put(kind, 2); }

    private static Bits AsIs(uint[] pixels, int width, int height, bool green, CancellationToken ct)
    {
        var bits = Begun(pixels, width, height);
        if (green) { Kind(bits, GreenKind); pixels = WithoutGreen(pixels); }
        bits.Put(0, 1);
        PutPicture(bits, pixels, width, height, whole: true, ct);
        return bits;
    }

    /// <summary>Red and blue as their distance from green: in grey letters all three rise and fall together.</summary>
    private static uint[] WithoutGreen(uint[] pixels)
    {
        var made = new uint[pixels.Length];
        for (int i = 0; i < made.Length; i++)
        {
            uint p = pixels[i], g = p >> 8 & 0xFF;
            made[i] = p & 0xFF00FF00 | (p >> 16 & 0xFF) - g << 16 & 0x00FF0000 | (p & 0xFF) - g & 0xFF;
        }
        return made;
    }

    /// <summary>The colours of a picture that has at most 256, in order; null when there are more.</summary>
    internal static uint[]? Palette(uint[] pixels)
    {
        var found = new HashSet<uint>();
        uint last = ~pixels[0];
        foreach (var p in pixels)
        {
            if (p == last) continue;
            last = p;
            if (found.Add(p) && found.Count > 256) return null;
        }
        return [.. found.Order()];
    }

    private static Bits WithPalette(uint[] pixels, uint[] colours, int width, int height, CancellationToken ct)
    {
        var bits = Begun(pixels, width, height);
        Kind(bits, PaletteKind);
        bits.Put((uint)(colours.Length - 1), 8);
        var steps = new uint[colours.Length];
        for (int i = 0; i < steps.Length; i++) steps[i] = i == 0 ? colours[0] : Minus(colours[i], colours[i - 1]);
        PutPicture(bits, steps, steps.Length, 1, whole: false, ct);
        bits.Put(0, 1);

        // With 2, 4 or 16 colours several pixels share one number.
        int shared = colours.Length <= 2 ? 3 : colours.Length <= 4 ? 2 : colours.Length <= 16 ? 1 : 0, each = 8 >> shared, mask = (1 << shared) - 1;
        int across = width + mask >> shared;
        var numbers = new Dictionary<uint, uint>(colours.Length);
        for (int i = 0; i < colours.Length; i++) numbers[colours[i]] = (uint)i;
        var packed = new uint[across * height];
        uint last = colours[0], number = 0;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                uint p = pixels[y * width + x];
                if (p != last) (last, number) = (p, numbers[p]);
                packed[y * across + (x >> shared)] |= number << (x & mask) * each + 8;
            }
        for (int i = 0; i < packed.Length; i++) packed[i] |= 0xFF000000;
        PutPicture(bits, packed, across, height, whole: true, ct);
        return bits;
    }

    // ------------------------------------------------------------------ bits

    /// <summary>A growing row of bits, the lowest of each byte first.</summary>
    internal sealed class Bits(int room = 256)
    {
        private byte[] _data = new byte[Math.Max(16, room)];
        private int _length, _count;
        private ulong _held;

        public void Put(uint value, int count)
        {
            _held |= (ulong)value << _count;
            _count += count;
            if (_count < 32) return;
            if (_length + 4 > _data.Length) Array.Resize(ref _data, _data.Length * 2);
            BinaryPrimitives.WriteUInt32LittleEndian(_data.AsSpan(_length), (uint)_held);
            _length += 4;
            _held >>= 32;
            _count -= 32;
        }

        public int Bytes => _length + (_count + 7) / 8;

        public byte[] ToArray()
        {
            var all = new byte[Bytes];
            _data.AsSpan(0, _length).CopyTo(all);
            for (int i = _length, shift = 0; i < all.Length; i++, shift += 8) all[i] = (byte)(_held >> shift);
            return all;
        }
    }

    // ------------------------------------------------------------------ arithmetic with four bytes at once

    private static uint Minus(uint a, uint b)
    {
        uint ag = 0x00FF00FF + (a & 0xFF00FF00) - (b & 0xFF00FF00), rb = 0xFF00FF00 + (a & 0x00FF00FF) - (b & 0x00FF00FF);
        return ag & 0xFF00FF00 | rb & 0x00FF00FF;
    }

    private static uint Middle(uint a, uint b) => ((a ^ b) & 0xFEFEFEFE) / 2 + (a & b);

    private static float Log2(double v) => (float)Math.Log2(v);
}
