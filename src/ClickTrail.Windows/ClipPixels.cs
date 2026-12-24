using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace ClickTrail.Windows;

/// <summary>Work on the pixels of a clip's pictures (blue, green, red and a fourth byte that says nothing).</summary>
internal static unsafe class ClipPixels
{
    private const int Steps = 256;
    /// <summary>How much each of four pixels in a row counts for a place between the middle two: a curve through them, so that edges stay sharp.</summary>
    private static readonly float[] Curve = MadeCurve();

    private static float[] MadeCurve()
    {
        var made = new float[(Steps + 1) * 4];
        for (int i = 0; i <= Steps; i++)
        {
            float t = i / (float)Steps, t2 = t * t, t3 = t2 * t;
            made[i * 4] = -0.5f * t3 + t2 - 0.5f * t;
            made[i * 4 + 1] = 1.5f * t3 - 2.5f * t2 + 1;
            made[i * 4 + 2] = -1.5f * t3 + 2 * t2 + 0.5f * t;
            made[i * 4 + 3] = 0.5f * t3 - 0.5f * t2;
        }
        return made;
    }

    /// <summary>
    /// A picture made from the places of another: <paramref name="places"/> says for a row where each of its pixels is
    /// taken from (in pixels, 0.5 at the middle of the first). Past the edge, the edge goes on.
    /// </summary>
    public static byte[] Placed(byte[] from, int fw, int fh, int w, int h, Action<int, double[], double[]> places)
    {
        var to = GC.AllocateUninitializedArray<byte>(w * h * 4);
        Parallel.For(0, h, () => (new double[w], new double[w]), (y, _, at) =>
        {
            var (us, vs) = at;
            places(y, us, vs);
            fixed (byte* source = from, target = &to[y * w * 4])
            fixed (short* curve = Whole)
                for (int x = 0; x < w; x++) *(uint*)(target + x * 4) = Cubic(source, fw, fh, us[x], vs[x], curve);
            return at;
        }, _ => { });
        return to;
    }

    /// <summary>The colour at a place of a picture, between its pixels.</summary>
    public static uint Taken(byte[] from, int w, int h, double u, double v)
    {
        fixed (byte* p = from)
        fixed (short* curve = Whole)
            return Cubic(p, w, h, u, v, curve);
    }

    /// <summary>
    /// One small square of a picture taken from a place nearby (all of it by the same distance, so it is quick), each row
    /// in the light wanted.
    /// </summary>
    /// <param name="rows">For each row what blue, green and red are multiplied by; nothing without one.</param>
    /// <param name="work">Room for (high + 3) rows of wide pixels.</param>
    public static void Square(byte[] from, int w, int h, int x, int y, int wide, int high, double dx, double dy, float[]? rows, byte[] to, float[] work)
    {
        int ix = (int)Math.Floor(dx), iy = (int)Math.Floor(dy), u = x + ix, v = y + iy;
        int fx = (int)((dx - ix) * Steps + 0.5) * 4, fy = (int)((dy - iy) * Steps + 0.5) * 4;
        bool inside = u >= 1 && v >= 1 && u + wide + 2 < w && v + high + 2 < h;
        fixed (byte* source = from, target = to)
        fixed (float* curve = Curve, line = work)
        {
            if (fx == 0 && fy == 0 && inside && rows is null)
            {
                for (int j = 0; j < high; j++) Buffer.MemoryCopy(source + ((v + j) * (long)w + u) * 4, target + ((y + j) * (long)w + x) * 4, wide * 4, wide * 4);
                return;
            }
            float* across = curve + fx, down = curve + fy;
            for (int j = 0; j < high + 3; j++)
            {
                byte* row = source + Math.Clamp(v - 1 + j, 0, h - 1) * (long)w * 4;
                float* made = line + j * wide * 4;
                if (inside)
                    for (int i = 0; i < wide; i++)
                    {
                        byte* p = row + (u - 1 + i) * 4;
                        (Four(p) * across[0] + Four(p + 4) * across[1] + Four(p + 8) * across[2] + Four(p + 12) * across[3]).Store(made + i * 4);
                    }
                else
                    for (int i = 0; i < wide; i++)
                        (Four(row + Math.Clamp(u - 1 + i, 0, w - 1) * 4) * across[0] + Four(row + Math.Clamp(u + i, 0, w - 1) * 4) * across[1]
                            + Four(row + Math.Clamp(u + 1 + i, 0, w - 1) * 4) * across[2] + Four(row + Math.Clamp(u + 2 + i, 0, w - 1) * 4) * across[3]).Store(made + i * 4);
            }
            for (int j = 0; j < high; j++)
            {
                float* a = line + j * wide * 4, b = a + wide * 4, c = b + wide * 4, d = c + wide * 4;
                byte* put = target + ((y + j) * (long)w + x) * 4;
                var light = rows is null ? Vector128.Create(1f) : Vector128.Create(rows[(y + j) * 3], rows[(y + j) * 3 + 1], rows[(y + j) * 3 + 2], 1);
                for (int i = 0; i < wide * 4; i += 4)
                {
                    var sum = (Vector128.Load(a + i) * down[0] + Vector128.Load(b + i) * down[1] + Vector128.Load(c + i) * down[2] + Vector128.Load(d + i) * down[3]) * light;
                    *(uint*)(put + i) = Packed(sum);
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<float> Four(byte* p) => Vector128.ConvertToSingle(Vector128.WidenLower(Vector128.WidenLower(Vector128.CreateScalarUnsafe(*(uint*)p).AsByte())).AsInt32());

    /// <summary>Four numbers as the bytes of one pixel.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Packed(Vector128<float> v)
    {
        var whole = Vector128.ConvertToInt32(Vector128.Min(Vector128.Max(v + Vector128.Create(0.5f), Vector128<float>.Zero), Vector128.Create(255f)));
        var words = Vector128.Narrow(whole, whole);
        return Vector128.Narrow(words.AsUInt16(), words.AsUInt16()).AsUInt32()[0] | 0xFF000000u;
    }

    private const int Unit = 2048;
    /// <summary>The same curve in whole numbers (<see cref="Unit"/> is 1), each four adding up to it exactly.</summary>
    private static readonly short[] Whole = MadeWhole();

    private static short[] MadeWhole()
    {
        var made = Curve.Select(v => (short)MathF.Round(v * Unit)).ToArray();
        for (int i = 0; i < made.Length; i += 4) made[i + (made[i + 1] >= made[i + 2] ? 1 : 2)] += (short)(Unit - made[i] - made[i + 1] - made[i + 2] - made[i + 3]);
        return made;
    }

    /// <summary>For tests: the way for processors without the instructions wanted.</summary>
    internal static bool Plain;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Cubic(byte* from, int w, int h, double u, double v, short* curve)
    {
        u -= 0.5; v -= 0.5;
        int x = (int)Math.Floor(u), y = (int)Math.Floor(v);
        short* across = curve + (int)((u - x) * Steps + 0.5) * 4, down = curve + (int)((v - y) * Steps + 0.5) * 4;
        if (x >= 1 && y >= 1 && x < w - 2 && y < h - 2 && Ssse3.IsSupported && !Plain)
        {
            byte* row = from + ((y - 1) * (long)w + x - 1) * 4;
            long next = (long)w * 4;
            // Two pixels side by side: their blues, greens and reds next to one another, each pair weighed at once.
            var pairs = Vector128.Create((byte)0, 4, 1, 5, 2, 6, 3, 7, 8, 12, 9, 13, 10, 14, 11, 15);
            var (left, right) = (Vector128.Create(*(int*)across).AsInt16(), Vector128.Create(*(int*)(across + 2)).AsInt16());
            var half = Vector128.Create(16);
            Vector128<int> Line(byte* p)
            {
                var four = Ssse3.Shuffle(Vector128.Load(p), pairs);
                return Vector128.ShiftRightArithmetic(Sse2.MultiplyAddAdjacent(Vector128.WidenLower(four).AsInt16(), left) + Sse2.MultiplyAddAdjacent(Vector128.WidenUpper(four).AsInt16(), right) + half, 5);
            }
            var (a, b, c, d) = (Line(row), Line(row + next), Line(row + 2 * next), Line(row + 3 * next));
            var upper = Sse2.MultiplyAddAdjacent(Sse2.UnpackLow(Sse2.PackSignedSaturate(a, a), Sse2.PackSignedSaturate(b, b)), Vector128.Create(*(int*)down).AsInt16());
            var lower = Sse2.MultiplyAddAdjacent(Sse2.UnpackLow(Sse2.PackSignedSaturate(c, c), Sse2.PackSignedSaturate(d, d)), Vector128.Create(*(int*)(down + 2)).AsInt16());
            var whole = Vector128.ShiftRightArithmetic(upper + lower + Vector128.Create(1 << 16), 17);
            var words = Sse2.PackSignedSaturate(whole, whole);
            return Sse2.PackUnsignedSaturate(words, words).AsUInt32()[0] | 0xFF000000u;
        }
        uint made = 0xFF000000u;
        for (int k = 0; k < 3; k++)
        {
            int sum = 1 << 16;
            for (int j = 0; j < 4; j++)
            {
                byte* row = from + Math.Clamp(y - 1 + j, 0, h - 1) * (long)w * 4 + k;
                int line = 16;
                for (int i = 0; i < 4; i++) line += row[Math.Clamp(x - 1 + i, 0, w - 1) * 4] * across[i];
                sum += (line >> 5) * down[j];
            }
            made |= (uint)Math.Clamp(sum >> 17, 0, 255) << (8 * k);
        }
        return made;
    }
}
