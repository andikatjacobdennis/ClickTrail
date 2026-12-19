namespace ClickTrail.Windows;

/// <summary>
/// A soft blur of a frame's pixels (premultiplied BGRA, top row first): two box blurs across and two down, which
/// together look like a smooth (Gaussian) blur. Each pass keeps a running sum, so the time does not grow with the
/// size of the blur; rows, and strips of columns, are blurred side by side. A large blur is made on a copy half the
/// size and scaled back up: a quarter of the work, and at that softness it looks the same.
/// </summary>
internal static class PixelBlur
{
    /// <summary>From this radius (in pixels) up, the blur is made at half size.</summary>
    private const double HalfFrom = 6;

    /// <summary>
    /// A blurred copy of <paramref name="pixels"/>, about as soft as a Gaussian blur of <paramref name="radius"/> pixels;
    /// the pixels themselves when the radius is under one pixel.
    /// </summary>
    public static byte[] Blur(byte[] pixels, int width, int height, double radius)
    {
        if (Math.Round(radius / 1.15) < 1 || width < 2 || height < 2) return pixels;
        if (radius < HalfFrom || width < 16 || height < 16) return Full(pixels, width, height, radius);
        int hw = (width + 1) / 2, hh = (height + 1) / 2;
        return Double(Full(Half(pixels, width, height, hw, hh), hw, hh, radius / 2), hw, hh, width, height);
    }

    private static byte[] Full(byte[] pixels, int width, int height, double radius)
    {
        // Two box passes of half-width r spread a point about as far as a Gaussian of r × 1.15.
        int r = Math.Max(1, (int)Math.Round(radius / 1.15));
        r = Math.Min(r, Math.Max(1, Math.Min(width, height) / 2));
        var a = GC.AllocateUninitializedArray<byte>(width * height * 4);
        var b = GC.AllocateUninitializedArray<byte>(width * height * 4);
        Across(pixels, b, width, height, r);
        Down(b, a, width, height, r);
        Across(a, b, width, height, r);
        Down(b, a, width, height, r);
        return a;
    }

    private static void Across(byte[] from, byte[] to, int w, int h, int r)
    {
        int div = 2 * r + 1, scale = (1 << 16) / div;
        Parallel.For(0, h, y =>
        {
            int row = y * w * 4, s0 = 0, s1 = 0, s2 = 0, s3 = 0;
            for (int k = -r; k <= r; k++)
            {
                int i = row + Math.Clamp(k, 0, w - 1) * 4;
                s0 += from[i]; s1 += from[i + 1]; s2 += from[i + 2]; s3 += from[i + 3];
            }
            for (int x = 0; x < w; x++)
            {
                int o = row + x * 4;
                to[o] = (byte)((s0 * scale + (1 << 15)) >> 16);
                to[o + 1] = (byte)((s1 * scale + (1 << 15)) >> 16);
                to[o + 2] = (byte)((s2 * scale + (1 << 15)) >> 16);
                to[o + 3] = (byte)((s3 * scale + (1 << 15)) >> 16);
                int add = row + Math.Min(x + r + 1, w - 1) * 4, sub = row + Math.Max(x - r, 0) * 4;
                s0 += from[add] - from[sub]; s1 += from[add + 1] - from[sub + 1];
                s2 += from[add + 2] - from[sub + 2]; s3 += from[add + 3] - from[sub + 3];
            }
        });
    }

    private static void Down(byte[] from, byte[] to, int w, int h, int r)
    {
        const int Strip = 32;
        int div = 2 * r + 1, scale = (1 << 16) / div, stride = w * 4;
        Parallel.For(0, (w + Strip - 1) / Strip, s =>
        {
            int x0 = s * Strip, x1 = Math.Min(w, x0 + Strip), n = (x1 - x0) * 4, first = x0 * 4;
            var sums = new int[n];
            for (int k = -r; k <= r; k++)
            {
                int line = Math.Clamp(k, 0, h - 1) * stride + first;
                for (int i = 0; i < n; i++) sums[i] += from[line + i];
            }
            for (int y = 0; y < h; y++)
            {
                int line = y * stride + first;
                for (int i = 0; i < n; i++) to[line + i] = (byte)((sums[i] * scale + (1 << 15)) >> 16);
                int add = Math.Min(y + r + 1, h - 1) * stride + first, sub = Math.Max(y - r, 0) * stride + first;
                for (int i = 0; i < n; i++) sums[i] += from[add + i] - from[sub + i];
            }
        });
    }

    /// <summary>A copy half the size: each pixel the mean of the two by two it stands for (the last row and column repeat).</summary>
    private static byte[] Half(byte[] from, int w, int h, int hw, int hh)
    {
        var to = GC.AllocateUninitializedArray<byte>(hw * hh * 4);
        Parallel.For(0, hh, y =>
        {
            int top = 2 * y * w * 4, bottom = Math.Min(2 * y + 1, h - 1) * w * 4;
            for (int x = 0; x < hw; x++)
            {
                int l = 2 * x * 4, r = Math.Min(2 * x + 1, w - 1) * 4, o = (y * hw + x) * 4;
                for (int c = 0; c < 4; c++)
                    to[o + c] = (byte)((from[top + l + c] + from[top + r + c] + from[bottom + l + c] + from[bottom + r + c] + 2) >> 2);
            }
        });
        return to;
    }

    /// <summary>
    /// Back to full size, smoothly: each pixel mixed from the four half-size pixels nearest its middle, the nearer
    /// ones three times as much (the edges repeat).
    /// </summary>
    private static byte[] Double(byte[] from, int hw, int hh, int w, int h)
    {
        var to = GC.AllocateUninitializedArray<byte>(w * h * 4);
        Parallel.For(0, h, y =>
        {
            // An even row lies a quarter of a pixel above the middle of its half-size row, an odd one a quarter below.
            int near = y / 2, far = Math.Clamp(y % 2 == 0 ? near - 1 : near + 1, 0, hh - 1);
            int rn = near * hw * 4, rf = far * hw * 4, o = y * w * 4;
            for (int x = 0; x < w; x++, o += 4)
            {
                int cn = (x / 2) * 4, cf = Math.Clamp(x % 2 == 0 ? x / 2 - 1 : x / 2 + 1, 0, hw - 1) * 4;
                for (int c = 0; c < 4; c++)
                    to[o + c] = (byte)((9 * from[rn + cn + c] + 3 * from[rn + cf + c] + 3 * from[rf + cn + c] + from[rf + cf + c] + 8) >> 4);
            }
        });
        return to;
    }
}
