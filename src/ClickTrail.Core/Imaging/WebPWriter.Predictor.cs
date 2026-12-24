namespace ClickTrail.Core.Imaging;

public static partial class WebPWriter
{
    /// <summary>How many ways there are to guess a pixel from those before it.</summary>
    private const int Guesses = 14;

    /// <summary>
    /// Each pixel as its distance from what its neighbours let expect: photos and soft passages change little from one pixel to the next. For every tile
    /// of the picture the guess that comes nearest is chosen.
    /// </summary>
    private static Bits Predicted(uint[] pixels, int width, int height, CancellationToken ct)
    {
        const int tile = 4;
        var bits = Begun(pixels, width, height);
        Kind(bits, GreenKind);
        var from = WithoutGreen(pixels);
        Kind(bits, PredictorKind);
        bits.Put(tile - 2, 3);
        int across = width + (1 << tile) - 1 >> tile, down = height + (1 << tile) - 1 >> tile;
        var chosen = new uint[across * down];
        var rest = new uint[from.Length];
        Parallel.For(0, down, new ParallelOptions { CancellationToken = ct }, ty =>
        {
            var row = new uint[1 << tile];
            for (int tx = 0; tx < across; tx++)
            {
                int x0 = tx << tile, x1 = Math.Min(width, x0 + (1 << tile)), y0 = ty << tile, y1 = Math.Min(height, y0 + (1 << tile));
                int best = tx > 0 ? (int)(chosen[ty * across + tx - 1] >> 8 & 0xFF) : 11;
                long least = Cost(from, width, x0, x1, y0, y1, best, long.MaxValue);
                for (int guess = 1; guess < Guesses && least > 0; guess++)
                {
                    if (guess == best) continue;
                    long cost = Cost(from, width, x0, x1, y0, y1, guess, least);
                    if (cost < least) (least, best) = (cost, guess);
                }
                chosen[ty * across + tx] = 0xFF000000 | (uint)best << 8;
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++) rest[y * width + x] = Minus(from[y * width + x], Guess(from, width, x, y, best));
            }
        });
        PutPicture(bits, chosen, across, down, whole: false, ct);
        bits.Put(0, 1);
        PutPicture(bits, rest, width, height, whole: true, ct);
        return bits;
    }

    /// <summary>How far the pixels of a tile are from a guess: small distances need few bits, equal pixels none.</summary>
    private static long Cost(uint[] px, int width, int x0, int x1, int y0, int y1, int guess, long most)
    {
        long sum = 0;
        for (int y = y0; y < y1; y++)
        {
            for (int x = x0; x < x1; x++)
            {
                uint d = Minus(px[y * width + x], Guess(px, width, x, y, guess));
                if (d != 0) sum += 8 + Bits8[d & 0xFF] + Bits8[d >> 8 & 0xFF] + Bits8[d >> 16 & 0xFF] + Bits8[d >> 24];
            }
            if (sum >= most) return long.MaxValue;
        }
        return sum;
    }

    /// <summary>About four times the bits that a distance needs, from 0 at 0 to 32 at the farthest.</summary>
    private static readonly byte[] Bits8 = Enumerable.Range(0, 256).Select(v => (byte)Math.Round(4 * Math.Log2(1 + Math.Min(v, 256 - v)) * 8 / 7.0)).ToArray();

    private static uint Guess(uint[] px, int width, int x, int y, int guess)
    {
        int i = y * width + x;
        if (y == 0) return x == 0 ? 0xFF000000 : px[i - 1];
        if (x == 0) return px[i - width];
        uint left = px[i - 1], top = px[i - width], topLeft = px[i - width - 1];
        return guess switch
        {
            0 => 0xFF000000,
            1 => left,
            2 => top,
            3 => px[i - width + 1],
            4 => topLeft,
            5 => Middle(Middle(left, px[i - width + 1]), top),
            6 => Middle(left, topLeft),
            7 => Middle(left, top),
            8 => Middle(topLeft, top),
            9 => Middle(top, px[i - width + 1]),
            10 => Middle(Middle(left, topLeft), Middle(top, px[i - width + 1])),
            11 => Nearer(left, top, topLeft),
            12 => Slope(left, top, topLeft),
            _ => HalfSlope(Middle(left, top), topLeft),
        };
    }

    /// <summary>The left or the upper pixel, whichever is nearer to where the slope of the three leads.</summary>
    private static uint Nearer(uint left, uint top, uint topLeft)
    {
        int toLeft = 0, toTop = 0;
        for (int s = 0; s < 32; s += 8)
        {
            int l = (int)(left >> s & 0xFF), t = (int)(top >> s & 0xFF), c = (int)(topLeft >> s & 0xFF);
            toLeft += Math.Abs(t - c);
            toTop += Math.Abs(l - c);
        }
        return toLeft < toTop ? left : top;
    }

    private static uint Slope(uint left, uint top, uint topLeft)
    {
        uint made = 0;
        for (int s = 0; s < 32; s += 8) made |= (uint)Math.Clamp((int)(left >> s & 0xFF) + (int)(top >> s & 0xFF) - (int)(topLeft >> s & 0xFF), 0, 255) << s;
        return made;
    }

    private static uint HalfSlope(uint middle, uint topLeft)
    {
        uint made = 0;
        for (int s = 0; s < 32; s += 8)
        {
            int m = (int)(middle >> s & 0xFF), c = (int)(topLeft >> s & 0xFF);
            made |= (uint)Math.Clamp(m + (m - c) / 2, 0, 255) << s;
        }
        return made;
    }
}
