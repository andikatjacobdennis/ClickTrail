using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ClickTrail.Core.Video;

/// <summary>
/// A colour look as a table: for each of size³ evenly spaced colours, the colour it becomes. A colour in between is
/// worked out from the four nearest entries (tetrahedral interpolation, as colour tools do), which is exact wherever
/// the look itself is a straight-line change of the colour.
/// </summary>
public sealed class ColourLut
{
    public int Size { get; }

    /// <summary>Red changes fastest: entry (r, g, b) starts at ((b · Size + g) · Size + r) · 3, its values 0 to 1.</summary>
    internal readonly float[] Table;

    /// <summary>Goes up each time the table is changed in place (a blend made again), so remembered colours are forgotten.</summary>
    public int Version { get; private set; }

    private ColourLut(int size, float[] table)
    {
        Size = size;
        Table = table;
    }

    /// <summary>A table made from <paramref name="colour"/>, a function of red, green and blue (each 0 to 1).</summary>
    public static ColourLut Build(int size, Func<double, double, double, (double R, double G, double B)> colour)
    {
        if (size is < 2 or > 129) throw new ArgumentOutOfRangeException(nameof(size));
        var table = new float[size * size * size * 3];
        double step = 1.0 / (size - 1);
        Parallel.For(0, size, b =>
        {
            for (int g = 0; g < size; g++)
                for (int r = 0; r < size; r++)
                {
                    var (R, G, B) = colour(r * step, g * step, b * step);
                    int at = ((b * size + g) * size + r) * 3;
                    table[at] = (float)Math.Clamp(R, 0, 1);
                    table[at + 1] = (float)Math.Clamp(G, 0, 1);
                    table[at + 2] = (float)Math.Clamp(B, 0, 1);
                }
        });
        return new ColourLut(size, table);
    }

    /// <summary>The table that leaves every colour as it is.</summary>
    public static ColourLut Identity(int size) => Build(size, (r, g, b) => (r, g, b));

    /// <summary>
    /// Makes this table part way from <paramref name="from"/> to <paramref name="to"/> (0 = all <paramref name="from"/>);
    /// all three the same size. Used across a transition between scenes with different looks.
    /// </summary>
    public void BlendOf(ColourLut from, ColourLut to, double share)
    {
        if (from.Size != Size || to.Size != Size) throw new ArgumentException("The tables must be the same size.");
        float s = (float)Math.Clamp(share, 0, 1), k = 1 - s;
        var a = from.Table;
        var b = to.Table;
        for (int i = 0; i < Table.Length; i++) Table[i] = a[i] * k + b[i] * s;
        Version++;
    }

    /// <summary>A new table of this size to blend into.</summary>
    public ColourLut Blank() => new(Size, new float[Table.Length]);

    /// <summary>The colour (each 0 to 1) through the table.</summary>
    public (double R, double G, double B) Apply(double r, double g, double b)
    {
        int n = Size;
        static (int Cell, double Frac) Split(double v, int n)
        {
            double pos = Math.Clamp(v, 0, 1) * (n - 1);
            int cell = Math.Min((int)pos, n - 2);
            return (cell, pos - cell);
        }
        var (ir, fr) = Split(r, n);
        var (ig, fg) = Split(g, n);
        var (ib, fb) = Split(b, n);
        Span<double> o = stackalloc double[3];
        Tetrahedral(Table, n, ((ib * n + ig) * n + ir) * 3, fr, fg, fb, o);
        return (o[0], o[1], o[2]);
    }

    /// <summary>
    /// The colour at fractions (fr, fg, fb) inside the cell whose first corner starts at <paramref name="c000"/>:
    /// from the four corners of the one tetrahedron (of the cell's six) the colour lies in.
    /// </summary>
    internal static void Tetrahedral(float[] t, int n, int c000, double fr, double fg, double fb, Span<double> output)
    {
        int sr = 3, sg = 3 * n, sb = 3 * n * n;
        int c111 = c000 + sr + sg + sb, a, b;
        double w0, w1, w2, w3;
        if (fr > fg)
        {
            if (fg > fb) { a = c000 + sr; b = c000 + sr + sg; w0 = 1 - fr; w1 = fr - fg; w2 = fg - fb; w3 = fb; }
            else if (fr > fb) { a = c000 + sr; b = c000 + sr + sb; w0 = 1 - fr; w1 = fr - fb; w2 = fb - fg; w3 = fg; }
            else { a = c000 + sb; b = c000 + sr + sb; w0 = 1 - fb; w1 = fb - fr; w2 = fr - fg; w3 = fg; }
        }
        else
        {
            if (fb > fg) { a = c000 + sb; b = c000 + sg + sb; w0 = 1 - fb; w1 = fb - fg; w2 = fg - fr; w3 = fr; }
            else if (fb > fr) { a = c000 + sg; b = c000 + sg + sb; w0 = 1 - fg; w1 = fg - fb; w2 = fb - fr; w3 = fr; }
            else { a = c000 + sg; b = c000 + sr + sg; w0 = 1 - fg; w1 = fg - fr; w2 = fr - fb; w3 = fb; }
        }
        for (int c = 0; c < 3; c++) output[c] = w0 * t[c000 + c] + w1 * t[a + c] + w2 * t[b + c] + w3 * t[c111 + c];
    }
}

/// <summary>
/// A look without a look file, made ready for frames: the curves each channel goes through on its own (exposure,
/// temperature, contrast) as 256-entry tables, then saturation, the shadow and highlight tint and the lifted blacks,
/// worked out per pixel as <see cref="Looks.Grade"/> does them. Far quicker than a 3D table, and exact; a stretch of
/// pixels is worked out several at a time with the processor's vector instructions.
/// </summary>
public sealed class ToneCurves
{
    internal readonly float[] R = new float[256], G = new float[256], B = new float[256];
    internal readonly float Saturation, Fade, Split;

    public ToneCurves(Tone tone)
    {
        var alone = tone with { Saturation = 0, Split = 0, Fade = 0 };
        for (int v = 0; v < 256; v++)
        {
            var (r, g, b) = Looks.Grade(alone, null, 0, v / 255.0, v / 255.0, v / 255.0);
            (R[v], G[v], B[v]) = ((float)r, (float)g, (float)b);
        }
        Saturation = (float)(1 + tone.Saturation);
        Fade = (float)tone.Fade;
        Split = (float)tone.Split;
    }

    /// <summary>One colour (0xRRGGBB) through the look.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Apply(uint rgb)
    {
        float r = R[(rgb >> 16) & 255], g = G[(rgb >> 8) & 255], b = B[rgb & 255];
        if (Saturation != 1)
        {
            float y = 0.2126f * r + 0.7152f * g + 0.0722f * b;
            r = y + (r - y) * Saturation;
            g = y + (g - y) * Saturation;
            b = y + (b - y) * Saturation;
        }
        if (Split != 0)
        {
            float y = Math.Clamp(0.2126f * r + 0.7152f * g + 0.0722f * b, 0, 1), shadow = (1 - y) * (1 - y) * Split, light = y * y * Split;
            r += Looks.ShadowR * shadow + Looks.LightR * light;
            g += Looks.ShadowG * shadow + Looks.LightG * light;
            b += Looks.ShadowB * shadow + Looks.LightB * light;
        }
        if (Fade != 0)
        {
            r = Fade + r * (1 - Fade);
            g = Fade + g * (1 - Fade);
            b = Fade + b * (1 - Fade);
        }
        static uint Byte(float x) => (uint)(int)(Math.Clamp(x, 0, 1) * 255 + 0.5f);
        return (Byte(r) << 16) | (Byte(g) << 8) | Byte(b);
    }

    /// <summary>
    /// A stretch of premultiplied BGRA pixels through the look, in place: the curves one pixel at a time, the rest
    /// <see cref="Vector{T}.Count"/> pixels at a time. <paramref name="rs"/>, <paramref name="gs"/> and
    /// <paramref name="bs"/> are room for the stretch (one drawer''s own).
    /// </summary>
    internal void Stretch(Span<uint> px, float[] rs, float[] gs, float[] bs)
    {
        int n = px.Length;
        for (int i = 0; i < n; i++)
        {
            uint p = px[i];
            rs[i] = R[(p >> 16) & 255];
            gs[i] = G[(p >> 8) & 255];
            bs[i] = B[p & 255];
        }
        int lanes = Vector<float>.Count, k = 0;
        var kr = new Vector<float>(0.2126f);
        var kg = new Vector<float>(0.7152f);
        var kb = new Vector<float>(0.0722f);
        var zero = Vector<float>.Zero;
        var one = Vector<float>.One;
        var top = new Vector<float>(255f);
        var half = new Vector<float>(0.5f);
        var s = new Vector<float>(Saturation);
        var split = new Vector<float>(Split);
        var fade = new Vector<float>(Fade);
        var keep = new Vector<float>(1 - Fade);
        for (; k <= n - lanes; k += lanes)
        {
            var r = new Vector<float>(rs, k);
            var g = new Vector<float>(gs, k);
            var b = new Vector<float>(bs, k);
            if (Saturation != 1)
            {
                var y = r * kr + g * kg + b * kb;
                r = y + (r - y) * s;
                g = y + (g - y) * s;
                b = y + (b - y) * s;
            }
            if (Split != 0)
            {
                var y = Vector.Min(Vector.Max(r * kr + g * kg + b * kb, zero), one);
                var shadow = (one - y) * (one - y) * split;
                var light = y * y * split;
                r += shadow * Looks.ShadowR + light * Looks.LightR;
                g += shadow * Looks.ShadowG + light * Looks.LightG;
                b += shadow * Looks.ShadowB + light * Looks.LightB;
            }
            if (Fade != 0)
            {
                r = fade + r * keep;
                g = fade + g * keep;
                b = fade + b * keep;
            }
            (Vector.Min(Vector.Max(r, zero), one) * top + half).CopyTo(rs, k);
            (Vector.Min(Vector.Max(g, zero), one) * top + half).CopyTo(gs, k);
            (Vector.Min(Vector.Max(b, zero), one) * top + half).CopyTo(bs, k);
        }
        for (int i = 0; i < n; i++)
        {
            uint p = px[i], a = p >> 24;
            if (a == 255)
            {
                if (i < k) px[i] = 0xFF000000 | ((uint)(int)rs[i] << 16) | ((uint)(int)gs[i] << 8) | (uint)(int)bs[i];
                else px[i] = 0xFF000000 | Apply(p & 0xFFFFFF);
            }
            else if (a != 0)
            {
                // Premultiplied: the colour shown is each channel over the see-through amount.
                uint cr = Math.Min(255u, ((p >> 16) & 255) * 255 / a), cg = Math.Min(255u, ((p >> 8) & 255) * 255 / a), cb = Math.Min(255u, (p & 255) * 255 / a);
                uint v = Apply((cr << 16) | (cg << 8) | cb);
                uint Back(uint c) => (c * a + 127) / 255;
                px[i] = (a << 24) | (Back((v >> 16) & 255) << 16) | (Back((v >> 8) & 255) << 8) | Back(v & 255);
            }
        }
    }
}

/// <summary>A way to change one colour (0xRRGGBB to 0xRRGGBB), for the frame loop to use without a call per pixel.</summary>
internal interface IColourMap
{
    uint Map(uint rgb);

    /// <summary>Changes a whole stretch of pixels a quicker way, if the map has one; false to go pixel by pixel.</summary>
    bool Stretch(Span<uint> px);
}

/// <summary>
/// Puts whole frames through a look, quickly: a pixel the same as the one before it is copied, and colours worked out
/// once are remembered while that pays (a screen has few colours, so most pixels are found, not worked out).
/// </summary>
public sealed class FrameGrader
{
    private const int CacheBits = 16;
    private readonly uint[] _keys = new uint[1 << CacheBits], _values = new uint[1 << CacheBits];
    private readonly int[] _cell = new int[256];
    private readonly float[] _frac = new float[256];
    /// <summary>The table in use, 255 times larger plus a half (for rounding).</summary>
    private float[] _scaled = Array.Empty<float>();
    private object? _for;
    /// <summary>Room for one stretch of pixels worked out several at a time.</summary>
    private readonly float[] _rs = new float[Block], _gs = new float[Block], _bs = new float[Block];
    private const int Block = 2048;
    private int _forVersion = -1, _forSize;

    /// <summary>Colours worked out (not found again) in the last frame graded, for the speed tests.</summary>
    public int WorkedOut { get; private set; }

    /// <summary>
    /// Grades premultiplied BGRA pixels in place (as the frames are drawn) through a 3D table. See-through pixels are
    /// graded as the colour they show and keep their see-through amount.
    /// </summary>
    public void Apply(Span<byte> bgra, ColourLut lut)
    {
        if (!ReferenceEquals(lut, _for) || lut.Version != _forVersion)
        {
            Array.Clear(_keys);
            _for = lut;
            _forVersion = lut.Version;
            if (_scaled.Length != lut.Table.Length) _scaled = new float[lut.Table.Length];
            for (int i = 0; i < _scaled.Length; i++) _scaled[i] = lut.Table[i] * 255f + 0.5f;
            if (_forSize != lut.Size)
            {
                _forSize = lut.Size;
                for (int v = 0; v < 256; v++)
                {
                    double pos = v / 255.0 * (lut.Size - 1);
                    _cell[v] = Math.Min((int)pos, lut.Size - 2);
                    _frac[v] = (float)(pos - _cell[v]);
                }
            }
        }
        Run(MemoryMarshal.Cast<byte, uint>(bgra), new TableMap(_scaled, lut.Size, _cell, _frac));
    }

    /// <summary>Grades premultiplied BGRA pixels in place through a look without a look file (see <see cref="ToneCurves"/>).</summary>
    public void Apply(Span<byte> bgra, ToneCurves curves)
    {
        if (!ReferenceEquals(curves, _for))
        {
            Array.Clear(_keys);
            _for = curves;
            _forVersion = -1;
        }
        Run(MemoryMarshal.Cast<byte, uint>(bgra), new CurveMap(curves, _rs, _gs, _bs));
    }

    private readonly struct CurveMap(ToneCurves curves, float[] rs, float[] gs, float[] bs) : IColourMap
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint Map(uint rgb) => curves.Apply(rgb);

        public bool Stretch(Span<uint> px)
        {
            curves.Stretch(px, rs, gs, bs);
            return true;
        }
    }

    /// <summary>
    /// Tetrahedral interpolation in a table already 255 times larger plus a half. Every index is inside the table by
    /// construction: a cell is at most size − 2 along each side, so its far corner is the last entry.
    /// </summary>
    private readonly struct TableMap(float[] table, int n, int[] cell, float[] frac) : IColourMap
    {
        public bool Stretch(Span<uint> px) => false;

        public uint Map(uint rgb)
        {
            ref float t = ref MemoryMarshal.GetArrayDataReference(table);
            int r = (int)(rgb >> 16) & 255, g = (int)(rgb >> 8) & 255, b = (int)rgb & 255;
            float fr = frac[r], fg = frac[g], fb = frac[b];
            int sr = 3, sg = 3 * n, sb = 3 * n * n;
            int c000 = cell[r] * sr + cell[g] * sg + cell[b] * sb, c111 = c000 + sr + sg + sb, a, m;
            float w0, w1, w2, w3;
            if (fr > fg)
            {
                if (fg > fb) { a = c000 + sr; m = c000 + sr + sg; w0 = 1 - fr; w1 = fr - fg; w2 = fg - fb; w3 = fb; }
                else if (fr > fb) { a = c000 + sr; m = c000 + sr + sb; w0 = 1 - fr; w1 = fr - fb; w2 = fb - fg; w3 = fg; }
                else { a = c000 + sb; m = c000 + sr + sb; w0 = 1 - fb; w1 = fb - fr; w2 = fr - fg; w3 = fg; }
            }
            else
            {
                if (fb > fg) { a = c000 + sb; m = c000 + sg + sb; w0 = 1 - fb; w1 = fb - fg; w2 = fg - fr; w3 = fr; }
                else if (fb > fr) { a = c000 + sg; m = c000 + sg + sb; w0 = 1 - fg; w1 = fg - fb; w2 = fb - fr; w3 = fr; }
                else { a = c000 + sg; m = c000 + sr + sg; w0 = 1 - fg; w1 = fg - fr; w2 = fr - fb; w3 = fb; }
            }
            // The weights add up to 1, so each result lies between 0.5 and 255.5: cutting off the fraction rounds it.
            uint R = (uint)(int)(w0 * Unsafe.Add(ref t, c000) + w1 * Unsafe.Add(ref t, a) + w2 * Unsafe.Add(ref t, m) + w3 * Unsafe.Add(ref t, c111));
            uint G = (uint)(int)(w0 * Unsafe.Add(ref t, c000 + 1) + w1 * Unsafe.Add(ref t, a + 1) + w2 * Unsafe.Add(ref t, m + 1) + w3 * Unsafe.Add(ref t, c111 + 1));
            uint B = (uint)(int)(w0 * Unsafe.Add(ref t, c000 + 2) + w1 * Unsafe.Add(ref t, a + 2) + w2 * Unsafe.Add(ref t, m + 2) + w3 * Unsafe.Add(ref t, c111 + 2));
            return (Math.Min(255u, R) << 16) | (Math.Min(255u, G) << 8) | Math.Min(255u, B);
        }
    }

    private void Run<TMap>(Span<uint> px, TMap map) where TMap : struct, IColourMap
    {
        ref uint keys = ref MemoryMarshal.GetArrayDataReference(_keys);
        ref uint values = ref MemoryMarshal.GetArrayDataReference(_values);
        int worked = 0;
        uint lastIn = 0, lastOut = 0;
        bool have = false, remember = true;
        for (int start = 0; start < px.Length; start += Block)
        {
            int end = Math.Min(px.Length, start + Block), found = 0, made = 0;
            // Remembering colours pays only where they come back (a screen's few colours). On a photo almost every pixel
            // is a new colour, so it is left off there, and tried again every eighth stretch.
            bool cache = remember || ((start / Block) & 7) == 0;
            if (!cache && map.Stretch(px[start..end]))
            {
                worked += end - start;
                have = false;
                continue;
            }
            for (int i = start; i < end; i++)
            {
                uint p = px[i];
                if (have && p == lastIn)
                {
                    px[i] = lastOut;
                    continue;
                }
                uint a = p >> 24, o;
                if (a == 255)
                {
                    uint rgb = p & 0xFFFFFF;
                    if (cache)
                    {
                        int h = (int)((rgb * 2654435761u) >> (32 - CacheBits));
                        ref uint key = ref Unsafe.Add(ref keys, h);
                        if (key == (rgb | 0x1000000))
                        {
                            o = Unsafe.Add(ref values, h) | 0xFF000000;
                            found++;
                        }
                        else
                        {
                            uint v = map.Map(rgb);
                            key = rgb | 0x1000000;
                            Unsafe.Add(ref values, h) = v;
                            made++;
                            o = v | 0xFF000000;
                        }
                    }
                    else
                    {
                        o = map.Map(rgb) | 0xFF000000;
                        made++;
                    }
                }
                else if (a == 0) o = p;
                else
                {
                    // Premultiplied: the colour shown is each channel over the see-through amount.
                    uint R = Math.Min(255u, ((p >> 16) & 255) * 255 / a), G = Math.Min(255u, ((p >> 8) & 255) * 255 / a), B = Math.Min(255u, (p & 255) * 255 / a);
                    uint v = map.Map((R << 16) | (G << 8) | B);
                    made++;
                    uint Back(uint c) => (c * a + 127) / 255;
                    o = (a << 24) | (Back((v >> 16) & 255) << 16) | (Back((v >> 8) & 255) << 8) | Back(v & 255);
                }
                lastIn = p;
                lastOut = o;
                have = true;
                px[i] = o;
            }
            worked += made;
            if (cache) remember = found * 3 >= made;
        }
        WorkedOut = worked;
    }
}

/// <summary>
/// A colour look file (".cube", the plain-text look file colour tools share): a 3D table, or three 1D curves. Read
/// as the format describes it: keywords, then one "red green blue" line per entry, red changing fastest.
/// </summary>
public sealed class CubeLook
{
    public string Name { get; }
    public string? Title { get; private set; }
    public int Size { get; private set; }
    public bool Is3D { get; private set; }
    private float[] _data = Array.Empty<float>();
    private readonly double[] _min = { 0, 0, 0 }, _max = { 1, 1, 1 };

    private CubeLook(string name) => Name = name;

    /// <summary>The largest file read, and the largest tables: anything bigger is not a look file.</summary>
    public const long MaxBytes = 64L << 20;
    public const int Max3D = 129, Max1D = 65536;

    /// <summary>Reads a look file. Throws <see cref="InvalidDataException"/> with the reason (and the line) when it is not one.</summary>
    public static CubeLook Load(string path)
    {
        string name = Path.GetFileName(path);
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) throw new InvalidDataException($"The look file \"{name}\" was not found.");
            if (info.Length > MaxBytes) throw new InvalidDataException($"The look file \"{name}\" is too large to be a look file.");
            return Parse(File.ReadAllText(path), name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException($"The look file \"{name}\" could not be read ({ex.Message}).", ex);
        }
    }

    public static CubeLook Parse(string text, string name = "look.cube")
    {
        var look = new CubeLook(name);
        int expected = -1, count = 0, lineNo = 0;
        InvalidDataException Bad(string why) => new($"The look file \"{name}\", line {lineNo}: {why}");
        foreach (var raw in text.Split('\n'))
        {
            lineNo++;
            var line = raw.Trim();
            int hash = line.IndexOf('#');
            if (hash >= 0) line = line[..hash].Trim();
            if (line.Length == 0) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            string word = parts[0].ToUpperInvariant();
            if (char.IsLetter(word[0]))
            {
                if (count > 0) throw Bad($"\"{parts[0]}\" comes after the table has begun.");
                switch (word)
                {
                    case "TITLE":
                        look.Title = line[5..].Trim().Trim('"');
                        break;
                    case "LUT_3D_SIZE" or "LUT_1D_SIZE":
                        if (expected >= 0) throw Bad("the table's size is given twice.");
                        bool three = word == "LUT_3D_SIZE";
                        if (parts.Length != 2 || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int size)
                            || size < 2 || size > (three ? Max3D : Max1D))
                            throw Bad(three ? $"LUT_3D_SIZE must be a whole number from 2 to {Max3D}." : $"LUT_1D_SIZE must be a whole number from 2 to {Max1D}.");
                        look.Size = size;
                        look.Is3D = three;
                        expected = three ? size * size * size : size;
                        look._data = new float[expected * 3];
                        break;
                    case "DOMAIN_MIN" or "DOMAIN_MAX":
                        var into = word == "DOMAIN_MIN" ? look._min : look._max;
                        if (parts.Length != 4) throw Bad($"{word} needs three numbers.");
                        for (int c = 0; c < 3; c++) into[c] = Number(parts[c + 1]);
                        break;
                    case "LUT_1D_INPUT_RANGE" or "LUT_3D_INPUT_RANGE":
                        if (parts.Length != 3) throw Bad($"{word} needs two numbers.");
                        double lo = Number(parts[1]), hi = Number(parts[2]);
                        for (int c = 0; c < 3; c++) (look._min[c], look._max[c]) = (lo, hi);
                        break;
                    default:
                        break;      // keywords other tools add (their own settings) change nothing here
                }
                continue;
            }
            if (expected < 0) throw Bad("the table begins before LUT_3D_SIZE or LUT_1D_SIZE says how large it is.");
            if (parts.Length != 3) throw Bad("each entry needs three numbers: red, green and blue.");
            if (count >= expected) throw Bad($"there are more than the {expected} entries the size calls for.");
            for (int c = 0; c < 3; c++) look._data[count * 3 + c] = (float)Number(parts[c]);
            count++;
        }
        if (expected < 0) throw new InvalidDataException($"The look file \"{name}\" has no LUT_3D_SIZE or LUT_1D_SIZE: it is not a look file.");
        if (count != expected) throw new InvalidDataException($"The look file \"{name}\" has {count} entries; its size calls for {expected}.");
        for (int c = 0; c < 3; c++)
            if (!(look._max[c] > look._min[c])) throw new InvalidDataException($"The look file \"{name}\": DOMAIN_MAX must be above DOMAIN_MIN.");
        return look;

        double Number(string s) =>
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : throw Bad($"\"{s}\" is not a number.");
    }

    /// <summary>The colour (each 0 to 1) through the look.</summary>
    public (double R, double G, double B) Apply(double r, double g, double b)
    {
        double In(double v, int c) => Math.Clamp((v - _min[c]) / (_max[c] - _min[c]), 0, 1);
        r = In(r, 0);
        g = In(g, 1);
        b = In(b, 2);
        int n = Size;
        if (!Is3D)
        {
            double Curve(double v, int c)
            {
                double pos = v * (n - 1);
                int i = Math.Min((int)pos, n - 2);
                double f = pos - i;
                return _data[i * 3 + c] * (1 - f) + _data[(i + 1) * 3 + c] * f;
            }
            return (Curve(r, 0), Curve(g, 1), Curve(b, 2));
        }
        static (int, double) Split(double v, int n)
        {
            double pos = v * (n - 1);
            int cell = Math.Min((int)pos, n - 2);
            return (cell, pos - cell);
        }
        var (ir, fr) = Split(r, n);
        var (ig, fg) = Split(g, n);
        var (ib, fb) = Split(b, n);
        Span<double> o = stackalloc double[3];
        ColourLut.Tetrahedral(_data, n, ((ib * n + ig) * n + ir) * 3, fr, fg, fb, o);
        return (o[0], o[1], o[2]);
    }
}

/// <summary>How a look changes tone and colour, once its preset and its own adjustments are added together.</summary>
public readonly record struct Tone(double Exposure, double Contrast, double Saturation, double Temperature, double Fade = 0, double Split = 0,
    double Tint = 0, double Highlights = 0, double Shadows = 0, CurveSet? Curves = null, ChangeSet? Change = null, GreySet? Grey = null)
{
    public bool IsNone => Exposure == 0 && Contrast == 0 && Saturation == 0 && Temperature == 0 && Fade == 0 && Split == 0 && Tint == 0 && Highlights == 0 && Shadows == 0
        && Curves is null && Change is null && Grey is null;

    /// <summary>True when red, green and blue cannot be worked out each on its own: the dark or bright parts, a colour range, or a black and white mix.</summary>
    public bool Mixes => Highlights != 0 || Shadows != 0 || Change is not null || Grey is not null;
}

/// <summary>
/// The colour of a video: ready-made looks, the everyday adjustments (exposure, contrast, saturation, temperature, tint,
/// highlights and shadows), curves, single colour ranges, black and white, and a look file over them. Exposure,
/// temperature and tint work on the light itself (linear light), the rest on the picture as it is seen, as colour tools do.
/// </summary>
public static class Looks
{
    public static readonly string[] Presets = { "clean", "warm", "cool", "cinematic" };

    /// <summary>The table size used, as colour tools use for looks; a finer look file keeps its own (up to 65).</summary>
    public const int TableSize = 33;

    /// <summary>
    /// What each ready-made look does. Clean: a little more contrast and colour, nothing else. Warm and cool: the
    /// colour of the light. Cinematic: a firmer S-curve, quieter colour, slightly lifted blacks, and blue-green shadows
    /// with warm highlights (the "teal and orange" look of films).
    /// </summary>
    public static Tone Preset(string? name) => name?.ToLowerInvariant() switch
    {
        "clean" => new Tone(0, 0.12, 0.08, 0),
        "warm" => new Tone(0, 0.05, 0.06, 0.3),
        "cool" => new Tone(0, 0.05, 0, -0.3),
        "cinematic" => new Tone(0, 0.22, -0.15, 0.04, Fade: 0.035, Split: 1),
        _ => default,
    };

    public static Tone ToneOf(LookLayer look)
    {
        var p = Preset(look.Preset);
        return new Tone(Math.Clamp(p.Exposure + look.Exposure, -3, 3), Math.Clamp(p.Contrast + look.Contrast, -1, 1),
            Math.Clamp(p.Saturation + look.Saturation, -1, 1.5), Math.Clamp(p.Temperature + look.Temperature, -1, 1), p.Fade, p.Split,
            Math.Clamp(look.Tint, -1, 1), Math.Clamp(look.Highlights, -1, 1), Math.Clamp(look.Shadows, -1, 1), CurveSet.Of(look.Curves), ChangeSet.Of(look.Change), GreySet.Of(look.Grey));
    }

    /// <summary>True when the look changes colours at all (a preset, an adjustment, or a look file).</summary>
    public static bool ChangesColour(LookLayer? look) =>
        look is not null && (!ToneOf(look).IsNone || !string.IsNullOrWhiteSpace(look.Cube) && look.CubeStrength > 0);

    /// <summary>The look's table, or null when it leaves colours as they are.</summary>
    public static ColourLut? Table(LookLayer look, CubeLook? cube)
    {
        if (!ChangesColour(look)) return null;
        var tone = ToneOf(look);
        double strength = cube is null ? 0 : Math.Clamp(look.CubeStrength, 0, 1);
        int size = cube is { Is3D: true, Size: > TableSize } ? Math.Min(65, cube.Size) : tone.Mixes || tone.Curves is not null ? 65 : TableSize;
        return ColourLut.Build(size, (r, g, b) => Grade(tone, strength > 0 ? cube : null, strength, r, g, b));
    }

    internal static double ToLinear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    internal static double ToEncoded(double l) => l <= 0.0031308 ? l * 12.92 : 1.055 * Math.Pow(l, 1 / 2.4) - 0.055;

    /// <summary>The light of red, green and blue for a colour temperature (-1 cooler to 1 warmer) and a tint (-1 greener to 1 pinker), leaving white as bright.</summary>
    internal static (double R, double G, double B) WhiteGains(double temperature, double tint = 0)
    {
        double r = 1 + 0.25 * temperature + 0.08 * tint, g = 1 - 0.16 * tint, b = 1 - 0.25 * temperature + 0.08 * tint;
        double y = 0.2126 * r + 0.7152 * g + 0.0722 * b;
        return (r / y, g / y, b / y);
    }

    /// <summary>
    /// The dark and the bright parts moved each on their own: a push that is strongest a quarter of the way from black (or
    /// from white) and gone at black, at white and on the other side. Down is held a little, so what was brighter stays brighter.
    /// </summary>
    public static double Parts(double x, double highlights, double shadows)
    {
        double u = 1 - x;
        return x + shadows * (shadows > 0 ? 1.5 : 0.95) * x * u * u * u + highlights * (highlights > 0 ? 0.95 : 1.5) * u * x * x * x;
    }

    /// <summary>The tint added at brightness <paramref name="y"/> (0 to 1): blue-green in the shadows, warm in the highlights.</summary>
    public static (double R, double G, double B) SplitTint(double y, double split)
    {
        double shadow = (1 - y) * (1 - y) * split, light = y * y * split;
        return (ShadowR * shadow + LightR * light, ShadowG * shadow + LightG * light, ShadowB * shadow + LightB * light);
    }

    /// <summary>The tint in the shadows (blue-green) and in the highlights (warm), at full strength.</summary>
    internal const float ShadowR = -0.035f, ShadowG = 0.012f, ShadowB = 0.045f, LightR = 0.045f, LightG = 0.012f, LightB = -0.05f;

    /// <summary>The look made ready for frames without a 3D table, or null when it needs one (it has a look file) or changes nothing.</summary>
    public static ToneCurves? Curves(LookLayer look) =>
        ChangesColour(look) && (string.IsNullOrWhiteSpace(look.Cube) || look.CubeStrength <= 0) && ToneOf(look) is { Mixes: false } tone ? new ToneCurves(tone) : null;

    /// <summary>One colour (each 0 to 1, as seen) through a tone and a look file.</summary>
    public static (double R, double G, double B) Grade(Tone tone, CubeLook? cube, double cubeStrength, double r, double g, double b)
    {
        // One colour range on its own comes first: the colour named is the one in the picture.
        if (tone.Change is { } change) (r, g, b) = change.Apply(r, g, b);
        if (tone.Exposure != 0 || tone.Temperature != 0 || tone.Tint != 0)
        {
            double k = Math.Pow(2, tone.Exposure);
            var (kr, kg, kb) = WhiteGains(tone.Temperature, tone.Tint);
            // Brighter light rolls off into the highlights instead of clipping: the brightest colour comes out white, and
            // everything under 60% light stays exactly as the stops say.
            double most = k * Math.Max(kr, Math.Max(kg, kb)), knee = 0.6, room = (most - knee) / (1 - knee);
            double Shoulder(double l)
            {
                if (room <= 1 || l <= knee) return l;
                double u = (l - knee) / (1 - knee), a = (room - 1) / room;
                return knee + (1 - knee) * u / (1 + a * u);
            }
            r = ToEncoded(Shoulder(ToLinear(r) * k * kr));
            g = ToEncoded(Shoulder(ToLinear(g) * k * kg));
            b = ToEncoded(Shoulder(ToLinear(b) * k * kb));
        }
        if (tone.Highlights != 0 || tone.Shadows != 0)
        {
            // By how bright the colour is as a whole: its hue stays, and its strength goes half the way with the light.
            (r, g, b) = (Math.Clamp(r, 0, 1), Math.Clamp(g, 0, 1), Math.Clamp(b, 0, 1));
            double y = 0.2126 * r + 0.7152 * g + 0.0722 * b, to = Parts(y, tone.Highlights, tone.Shadows), k = y > 1e-6 ? Math.Sqrt(to / y) : 1;
            foreach (double v in stackalloc[] { r, g, b })
                if (v > y + 1e-9) k = Math.Min(k, (1 - to) / (v - y)); else if (v < y - 1e-9) k = Math.Min(k, to / (y - v));
            (r, g, b) = (to + (r - y) * k, to + (g - y) * k, to + (b - y) * k);
        }
        if (tone.Contrast != 0)
        {
            // An S-curve through the middle grey that keeps black black and white white.
            double S(double x) => x + tone.Contrast * (x * x * (3 - 2 * x) - x);
            r = S(Math.Clamp(r, 0, 1));
            g = S(Math.Clamp(g, 0, 1));
            b = S(Math.Clamp(b, 0, 1));
        }
        if (tone.Curves is { } curves) (r, g, b) = curves.Apply(r, g, b);
        if (tone.Grey is { } grey) (r, g, b) = grey.Apply(r, g, b);
        else if (tone.Saturation != 0)
        {
            double y = 0.2126 * r + 0.7152 * g + 0.0722 * b, k = 1 + tone.Saturation;
            r = y + (r - y) * k;
            g = y + (g - y) * k;
            b = y + (b - y) * k;
        }
        if (tone.Split != 0)
        {
            var (dr, dg, db) = SplitTint(Math.Clamp(0.2126 * r + 0.7152 * g + 0.0722 * b, 0, 1), tone.Split);
            r += dr;
            g += dg;
            b += db;
        }
        if (tone.Fade != 0)
        {
            r = tone.Fade + r * (1 - tone.Fade);
            g = tone.Fade + g * (1 - tone.Fade);
            b = tone.Fade + b * (1 - tone.Fade);
        }
        r = Math.Clamp(r, 0, 1);
        g = Math.Clamp(g, 0, 1);
        b = Math.Clamp(b, 0, 1);
        if (cube is not null && cubeStrength > 0)
        {
            var (cr, cg, cb) = cube.Apply(r, g, b);
            r += (cr - r) * cubeStrength;
            g += (cg - g) * cubeStrength;
            b += (cb - b) * cubeStrength;
        }
        return (r, g, b);
    }
}

/// <summary>
/// The looks of one composition made ready once, before any frame is drawn: look files read and tables worked out,
/// shared by every drawer.
/// </summary>
public sealed class LookBook
{
    private readonly Dictionary<LookLayer, ColourLut?> _tables = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LookLayer, ToneCurves?> _curves = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LookLayer, string> _ids = new(ReferenceEqualityComparer.Instance);
    private readonly VideoComposition _composition;

    private LookBook(VideoComposition composition) => _composition = composition;

    /// <summary>Reads every look file the composition names. Throws <see cref="InvalidDataException"/> naming the file when one cannot be used.</summary>
    public static LookBook Prepare(VideoComposition composition)
    {
        var book = new LookBook(composition);
        var cubes = new Dictionary<string, CubeLook>(StringComparer.OrdinalIgnoreCase);
        var cubeIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var look in new[] { composition.Look }.Concat(composition.Scenes.Select(s => s.Look)).Concat(composition.Scenes.SelectMany(s => s.Elements ?? new()).Select(e => e.Look)).OfType<LookLayer>())
        {
            if (book._tables.ContainsKey(look)) continue;
            CubeLook? cube = null;
            if (look.Cube is { Length: > 0 } path && look.CubeStrength > 0 && !cubes.TryGetValue(path, out cube))
            {
                cubes[path] = cube = CubeLook.Load(path);
                cubeIds[path] = FileId(path);
            }
            book._tables[look] = Looks.Table(look, cube);
            book._curves[look] = Looks.Curves(look);
            // What the look does, written out: its settings, and its look file by what is in it (not where it is).
            book._ids[look] = System.Text.Json.JsonSerializer.Serialize(look, VideoComposition.Json) + "|" +
                              (cube is not null ? cubeIds[look.Cube!] : "");
        }
        return book;
    }

    /// <summary>The look scene <paramref name="index"/> is seen in: its own, or the video's.</summary>
    public LookLayer? LookOf(int index) => _composition.Scenes[index].Look ?? _composition.Look;

    public ColourLut? TableOf(LookLayer? look) => look is not null && _tables.TryGetValue(look, out var table) ? table : null;

    /// <summary>The quicker way through a look without a look file (null for a look that needs its table).</summary>
    public ToneCurves? CurvesOf(LookLayer? look) => look is not null && _curves.TryGetValue(look, out var curves) ? curves : null;

    /// <summary>
    /// What <paramref name="look"/> does to a frame, written out the same in every run (the look file by its contents),
    /// so a frame drawn under it can be known again in a later render.
    /// </summary>
    public string IdOf(LookLayer? look) => look is not null && _ids.TryGetValue(look, out var id) ? id : "";

    /// <summary>A file's contents as a short fingerprint.</summary>
    public static string FileId(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(fs));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "unreadable " + path; }
    }

    /// <summary>True when some scene's frames are changed at all (colour or finish).</summary>
    public bool Any => new[] { _composition.Look }.Concat(_composition.Scenes.Select(s => s.Look)).OfType<LookLayer>().Any(l => Looks.ChangesColour(l) || FrameFinish.Wanted(l));
}

/// <summary>
/// Finishing touches over the whole frame, each off unless the look asks for it: a vignette (edges a little darker),
/// film grain (fine moving noise, strongest in the mid-tones) and light leaks (soft warm glows drifting in from the
/// edges, as when light gets into a film camera). Whole-number arithmetic on whole pixels, one frame per drawer.
/// </summary>
public sealed class FrameFinish
{
    private readonly int _w, _h;
    private readonly int[] _dx2, _dy2;
    private readonly ushort[] _vignette = new ushort[2049];
    private double _vignetteAmount = -1;
    private int _vignetteFrom;
    /// <summary>The two glows across (x) and down (y), in 4096ths: their product is a glow's strength at a pixel.</summary>
    private readonly int[] _lx1, _ly1, _lx2, _ly2;

    private const int NoiseSide = 512;
    private static readonly Lazy<int[]> Noise = new(() =>
    {
        // Gaussian noise, the same every run (grain is part of the picture: a render must come out the same twice).
        var random = new Random(20261219);
        var n = new int[NoiseSide * NoiseSide];
        for (int i = 0; i < n.Length; i++)
        {
            double u = 1 - random.NextDouble(), v = random.NextDouble();
            n[i] = (int)Math.Clamp(Math.Round(32 * Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * v)), -127, 127);
        }
        return n;
    });

    public FrameFinish(int width, int height)
    {
        (_w, _h) = (width, height);
        // Squared distance from the middle in 1/1024ths, across (x) and down (y): an ellipse the shape of the frame.
        _dx2 = new int[width];
        _dy2 = new int[height];
        for (int x = 0; x < width; x++) { double d = (x + 0.5 - width / 2.0) / (width / 2.0); _dx2[x] = (int)Math.Round(d * d * 1023); }
        for (int y = 0; y < height; y++) { double d = (y + 0.5 - height / 2.0) / (height / 2.0); _dy2[y] = (int)Math.Round(d * d * 1023); }
        _lx1 = new int[width];
        _lx2 = new int[width];
        _ly1 = new int[height];
        _ly2 = new int[height];
    }

    public static bool Wanted(LookLayer? look) => look is not null && (look.Vignette > 0 || look.Grain > 0 || look.LightLeaks > 0);

    /// <summary>True when the finish changes from frame to frame (grain and light leaks), so no frame is a copy of the one before.</summary>
    public static bool Moves(double grain, double leaks) => grain > 0 || leaks > 0;

    /// <summary>Darkens the edges of premultiplied BGRA pixels in place: the corners by about half of <paramref name="amount"/>, the middle not at all.</summary>
    public void Vignette(Span<byte> bgra, double amount)
    {
        if (amount <= 0) return;
        if (amount != _vignetteAmount)
        {
            _vignetteAmount = amount;
            _vignetteFrom = _vignette.Length;
            for (int i = _vignette.Length - 1; i >= 0; i--)
            {
                double d = Math.Sqrt(i / 1023.0), u = Math.Clamp((d - 0.5) / (1.42 - 0.5), 0, 1);
                _vignette[i] = (ushort)Math.Round(256 * (1 - 0.55 * Math.Clamp(amount, 0, 1) * u * u * (3 - 2 * u)));
                if (_vignette[i] < 256) _vignetteFrom = i;      // the nearest distance that is darkened at all
            }
        }
        var px = MemoryMarshal.Cast<byte, uint>(bgra);
        for (int y = 0; y < _h; y++)
        {
            int dy = _dy2[y], row = y * _w;
            // The middle of the row is left as it is: only the stretch from each end to where darkening stops.
            int reach = 0;
            while (reach < _w / 2 && _dx2[reach] + dy >= _vignetteFrom) reach++;
            Darken(px.Slice(row, reach), _dx2.AsSpan(0, reach), dy);
            Darken(px.Slice(row + _w - reach, reach), _dx2.AsSpan(_w - reach, reach), dy);
        }
    }

    private void Darken(Span<uint> px, ReadOnlySpan<int> dx2, int dy)
    {
        for (int x = 0; x < px.Length; x++)
        {
            uint g = _vignette[dx2[x] + dy], p = px[x];
            // Red and blue in one multiplication, green on its own; the see-through amount is kept.
            uint rb = (((p & 0x00FF00FF) * g + 0x00800080) >> 8) & 0x00FF00FF;
            uint gg = ((((p >> 8) & 0xFF) * g + 0x80) >> 8) << 8;
            px[x] = (p & 0xFF000000) | rb | gg;
        }
    }

    /// <summary>
    /// A new frame: <paramref name="source"/> with grain and light leaks for time <paramref name="time"/> (seconds) and
    /// frame <paramref name="frame"/>. The same time and frame always give the same picture. Several pixels are worked
    /// out at a time with the processor's vector instructions.
    /// </summary>
    public byte[] Moving(byte[] source, double time, int frame, double grain, double leaks)
    {
        var output = GC.AllocateUninitializedArray<byte>(source.Length);
        var src = MemoryMarshal.Cast<byte, int>(source.AsSpan());
        var dst = MemoryMarshal.Cast<byte, int>(output.AsSpan());
        bool leaking = leaks > 0, grainy = grain > 0;
        if (leaking) LeaksAt(time, Math.Clamp(leaks, 0, 1));
        var how = new Touches(leaking, grainy, (float)(Math.Clamp(grain, 0, 1) * 56));
        uint hash = (uint)frame * 2654435761u;
        int ox = (int)(hash & (NoiseSide - 1)), oy = (int)((hash >> 9) & (NoiseSide - 1));
        var noise = Noise.Value;
        for (int y = 0; y < _h; y++)
        {
            int row = y * _w, ly1 = leaking ? _ly1[y] : 0, ly2 = leaking ? _ly2[y] : 0;
            var noiseRow = noise.AsSpan(((y + oy) & (NoiseSide - 1)) * NoiseSide, NoiseSide);
            // Stretches over which the noise runs on without wrapping round its tile.
            for (int x = 0; x < _w;)
            {
                int at = (x + ox) & (NoiseSide - 1), length = Math.Min(_w - x, NoiseSide - at);
                Touch(src.Slice(row + x, length), dst.Slice(row + x, length), noiseRow.Slice(at, length), _lx1.AsSpan(x, length), _lx2.AsSpan(x, length), ly1, ly2, how);
                x += length;
            }
        }
        return output;
    }

    private readonly record struct Touches(bool Leaking, bool Grainy, float Grain);

    /// <summary>
    /// Light leaks and grain over a stretch of one row. Light leaks: a screen blend, as light adds to a picture
    /// (bright parts barely change, dark ones glow orange and rose). Grain: the same on every channel, strongest in the
    /// mid-tones, rounded to the nearest level (a plain shift would round down, and darken the picture a little).
    /// </summary>
    private static void Touch(ReadOnlySpan<int> src, Span<int> dst, ReadOnlySpan<int> noise, ReadOnlySpan<int> lx1, ReadOnlySpan<int> lx2, int ly1, int ly2, Touches how)
    {
        int lanes = Vector<int>.Count, k = 0, n = src.Length;
        if (Vector.IsHardwareAccelerated)
        {
            var bytes = new Vector<int>(255);
            var round12 = new Vector<int>(2048);
            var round8 = new Vector<int>(128);
            var amount = new Vector<float>(how.Grain);
            var floor = new Vector<float>(0.4f);
            var curve = new Vector<float>(2.4f);
            var half = new Vector<float>(0.5f);
            var level = new Vector<float>(1f / 255);
            for (; k <= n - lanes; k += lanes)
            {
                var p = new Vector<int>(src[k..]);
                var b = p & bytes;
                var g = Vector.ShiftRightLogical(p, 8) & bytes;
                var r = Vector.ShiftRightLogical(p, 16) & bytes;
                var a = Vector.ShiftRightLogical(p, 24);
                if (how.Leaking)
                {
                    var l1 = Vector.ShiftRightArithmetic(new Vector<int>(lx1[k..]) * ly1, 12);
                    var l2 = Vector.ShiftRightArithmetic(new Vector<int>(lx2[k..]) * ly2, 12);
                    var lg = Vector.ShiftRightArithmetic(l1 * 141 + l2 * 97, 8);
                    var lb = Vector.ShiftRightArithmetic(l1 * 56 + l2 * 115, 8);
                    r += Vector.ShiftRightArithmetic((a - r) * (l1 + l2) + round12, 12);
                    g += Vector.ShiftRightArithmetic((a - g) * lg + round12, 12);
                    b += Vector.ShiftRightArithmetic((a - b) * lb + round12, 12);
                }
                if (how.Grainy)
                {
                    var y = Vector.ConvertToSingle(Vector.ShiftRightArithmetic(r * 54 + g * 183 + b * 19, 8)) * level;
                    var strength = Vector.ConvertToInt32(amount * (floor + curve * y * (Vector<float>.One - y)) + half);
                    var d = Vector.ShiftRightArithmetic(new Vector<int>(noise[k..]) * strength + round8, 8);
                    r = Vector.Min(Vector.Max(r + d, Vector<int>.Zero), a);
                    g = Vector.Min(Vector.Max(g + d, Vector<int>.Zero), a);
                    b = Vector.Min(Vector.Max(b + d, Vector<int>.Zero), a);
                }
                (b | Vector.ShiftLeft(g, 8) | Vector.ShiftLeft(r, 16) | Vector.ShiftLeft(a, 24)).CopyTo(dst[k..]);
            }
        }
        for (; k < n; k++)
        {
            int p = src[k];
            int b = p & 255, g = (p >> 8) & 255, r = (p >> 16) & 255, a = (int)((uint)p >> 24);
            if (how.Leaking)
            {
                int l1 = (lx1[k] * ly1) >> 12, l2 = (lx2[k] * ly2) >> 12;
                int lg = (l1 * 141 + l2 * 97) >> 8, lb = (l1 * 56 + l2 * 115) >> 8;
                r += ((a - r) * (l1 + l2) + 2048) >> 12;
                g += ((a - g) * lg + 2048) >> 12;
                b += ((a - b) * lb + 2048) >> 12;
            }
            if (how.Grainy)
            {
                float y = ((r * 54 + g * 183 + b * 19) >> 8) * (1f / 255);
                int strength = (int)(how.Grain * (0.4f + 2.4f * y * (1 - y)) + 0.5f);
                int d = (noise[k] * strength + 128) >> 8;
                r = Math.Clamp(r + d, 0, a);
                g = Math.Clamp(g + d, 0, a);
                b = Math.Clamp(b + d, 0, a);
            }
            dst[k] = b | (g << 8) | (r << 16) | (a << 24);
        }
    }

    /// <summary>Two soft glows (orange from the left, rose from the lower right) that drift and breathe slowly.</summary>
    private void LeaksAt(double t, double amount)
    {
        double Wave(double period, double phase = 0) => Math.Sin(2 * Math.PI * t / period + phase);
        double i1 = amount * 0.42 * (0.65 + 0.35 * Wave(6.1)), i2 = amount * 0.3 * (0.6 + 0.4 * Wave(8.7, 1.3));
        double cx1 = _w * (-0.08 + 0.1 * Wave(13)), cy1 = _h * (0.25 + 0.3 * Wave(9.5)), sx1 = _w * 0.38, sy1 = _h * 0.55;
        double cx2 = _w * (1.06 + 0.08 * Wave(11, 2)), cy2 = _h * (0.85 + 0.2 * Wave(7.7, 0.7)), sx2 = _w * 0.3, sy2 = _h * 0.5;
        for (int x = 0; x < _w; x++)
        {
            double a = (x - cx1) / sx1, b = (x - cx2) / sx2;
            _lx1[x] = (int)Math.Round(4096 * Math.Exp(-a * a));
            _lx2[x] = (int)Math.Round(4096 * Math.Exp(-b * b));
        }
        for (int y = 0; y < _h; y++)
        {
            double a = (y - cy1) / sy1, b = (y - cy2) / sy2;
            _ly1[y] = (int)Math.Round(4096 * i1 * Math.Exp(-a * a));
            _ly2[y] = (int)Math.Round(4096 * i2 * Math.Exp(-b * b));
        }
    }
}

/// <summary>
/// Fixes for one picture, worked out once when it is loaded: less noise, a coloured background keyed out (green or
/// blue screen) or its dark or bright parts, the exposure and white balance set automatically, the colours of another
/// picture, and sharpening. Pixels are straight (not premultiplied) BGRA.
/// </summary>
public static class PictureFixer
{
    /// <param name="match">What brings a picture to the colours of the one its fix names (given its pixels once the fixes before it are made); null when it names none.</param>
    public static void Apply(byte[] bgra, int width, int height, PictureFix fix, Func<byte[], int, int, PictureMatch?>? match = null)
    {
        if (bgra.Length < width * height * 4 || width < 1 || height < 1) return;
        if (fix.Denoise > 0) Denoise(bgra, width, height, Math.Clamp(fix.Denoise, 0, 1));
        if (KeysLight(fix.Key)) KeyLight(bgra, width, height, fix.Key!.Trim().Equals("bright", StringComparison.OrdinalIgnoreCase), fix.KeyFrom ?? 0.04, fix.KeySoft ?? 1);
        else if (!string.IsNullOrWhiteSpace(fix.Key)) Key(bgra, width, height, fix.Key!);
        if (fix.Auto) AutoColour(bgra, width, height);
        if (fix.Matches && match is not null) match(bgra, width, height)?.Apply(bgra, width, height);
        if (fix.Sharpen > 0) Sharpen(bgra, width, height, Math.Clamp(fix.Sharpen, 0, 1));
    }

    /// <summary>True for the keys that go by how bright a part is ("dark", "bright") and not by its colour.</summary>
    public static bool KeysLight(string? key) => key?.Trim().ToLowerInvariant() is "dark" or "bright";

    /// <summary>
    /// Makes the dark (or the bright) parts clear: as clear as they are near black (or white), and their colour without it. So
    /// a glow filmed on black looks the same laid on black, and lights up anything else it is laid on.
    /// </summary>
    /// <param name="from">What is this near to black (white) is clear altogether.</param>
    /// <param name="soft">How far on it is solid: 1 at the very brightest (darkest), less for a harder edge.</param>
    public static void KeyLight(byte[] p, int w, int h, bool bright, double from, double soft)
    {
        from = Math.Clamp(from, 0, 0.99);
        double room = Math.Clamp(soft, 0.001, 1) * (1 - from);
        Parallel.For(0, h, y =>
        {
            for (int i = y * w * 4, end = i + w * 4; i < end; i += 4)
            {
                int b = p[i], g = p[i + 1], r = p[i + 2];
                double far = (bright ? 255 - Math.Min(b, Math.Min(g, r)) : Math.Max(b, Math.Max(g, r))) / 255.0, keep = Math.Clamp((far - from) / room, 0, 1);
                p[i + 3] = (byte)Math.Round(p[i + 3] * keep);
                if (keep is <= 0 or >= 1) continue;
                byte Own(int v) => (byte)Math.Clamp(Math.Round(bright ? 255 - (255 - v) / keep : v / keep), 0, 255);
                (p[i], p[i + 1], p[i + 2]) = (Own(b), Own(g), Own(r));
            }
        });
    }

    /// <summary>
    /// Smooths noise but keeps edges: each pixel becomes the average of its neighbours that are close to it in colour
    /// (a difference bigger than the noise is an edge, and is left out). Twice over for strong settings.
    /// </summary>
    public static void Denoise(byte[] p, int w, int h, double amount)
    {
        int threshold = (int)Math.Round(6 + 26 * amount), passes = amount > 0.5 ? 2 : 1;
        var from = p;
        var to = new byte[p.Length];
        for (int pass = 0; pass < passes; pass++)
        {
            var src = from;
            var dst = to;
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4;
                    int b = src[i], g = src[i + 1], r = src[i + 2];
                    int sb = 0, sg = 0, sr = 0, n = 0;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int yy = y + dy;
                        if (yy < 0 || yy >= h) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx;
                            if (xx < 0 || xx >= w) continue;
                            int j = (yy * w + xx) * 4;
                            int nb = src[j], ng = src[j + 1], nr = src[j + 2];
                            if (Math.Abs(nb - b) > threshold || Math.Abs(ng - g) > threshold || Math.Abs(nr - r) > threshold) continue;
                            sb += nb;
                            sg += ng;
                            sr += nr;
                            n++;
                        }
                    }
                    dst[i] = (byte)((sb + n / 2) / n);
                    dst[i + 1] = (byte)((sg + n / 2) / n);
                    dst[i + 2] = (byte)((sr + n / 2) / n);
                    dst[i + 3] = src[i + 3];
                }
            });
            (from, to) = (to, from);
        }
        if (!ReferenceEquals(from, p)) Buffer.BlockCopy(from, 0, p, 0, p.Length);
    }

    /// <summary>
    /// Unsharp masking, as photo tools sharpen: each pixel is pushed away from a slightly blurred copy of itself. Tiny
    /// differences (noise) are left alone.
    /// </summary>
    public static void Sharpen(byte[] p, int w, int h, double amount)
    {
        double k = 1.5 * amount;
        var across = new int[p.Length];
        // [1 2 1] across, then down: a small soft blur.
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
                for (int c = 0; c < 3; c++)
                {
                    int i = (y * w + x) * 4 + c;
                    int left = x > 0 ? p[i - 4] : p[i], right = x < w - 1 ? p[i + 4] : p[i];
                    across[i] = left + 2 * p[i] + right;
                }
        });
        var result = new byte[p.Length];
        Parallel.For(0, h, y =>
        {
            int up = Math.Max(0, y - 1) * w * 4, here = y * w * 4, down = Math.Min(h - 1, y + 1) * w * 4;
            for (int x = 0; x < w; x++)
            {
                int o = x * 4;
                for (int c = 0; c < 3; c++)
                {
                    int i = here + o + c;
                    double blur = (across[up + o + c] + 2 * across[i] + across[down + o + c]) / 16.0, d = p[i] - blur;
                    result[i] = Math.Abs(d) < 2 ? p[i] : (byte)Math.Clamp((int)Math.Round(p[i] + k * d), 0, 255);
                }
                result[here + o + 3] = p[here + o + 3];
            }
        });
        Buffer.BlockCopy(result, 0, p, 0, p.Length);
    }

    /// <summary>The key colour's main channel (0 blue, 1 green, 2 red in BGRA order) for "green", "blue" or a colour.</summary>
    public static int? KeyChannel(string key)
    {
        if (string.Equals(key, "green", StringComparison.OrdinalIgnoreCase)) return 1;
        if (string.Equals(key, "blue", StringComparison.OrdinalIgnoreCase)) return 0;
        if (Colour.Parse(key) is not { } c) return null;
        int[] v = { c.B, c.G, c.R };
        int main = Array.IndexOf(v, v.Max());
        int rest = Math.Max(v[(main + 1) % 3], v[(main + 2) % 3]);
        return v[main] - rest >= 40 ? main : null;      // a key colour must be plainly one of red, green or blue
    }

    /// <summary>
    /// Keys out a coloured background (a green or blue screen): pixels as strongly of the key colour as the background
    /// become see-through, pixels with none of it stay solid, and the edges between are part see-through. The key
    /// colour's tint is taken out of what stays (the "spill" a coloured screen casts on hair and skin). For "green" and
    /// "blue", the background's own colour is measured along the picture's edges.
    /// </summary>
    public static void Key(byte[] p, int w, int h, string key)
    {
        if (KeyChannel(key) is not { } main) return;
        int o1 = (main + 1) % 3, o2 = (main + 2) % 3;
        int strength;
        int[]? back = null;     // the background colour (blue, green, red), to take out of the edges
        if (Colour.Parse(key) is { } given && !string.Equals(key, "green", StringComparison.OrdinalIgnoreCase) && !string.Equals(key, "blue", StringComparison.OrdinalIgnoreCase))
        {
            int[] v = { given.B, given.G, given.R };
            strength = v[main] - Math.Max(v[o1], v[o2]);
            back = v;
        }
        else
        {
            // The background along the edges: pixels plainly of the key colour, their median difference.
            int band = Math.Max(2, Math.Min(w, h) * 3 / 100);
            var found = new List<int>();
            var channels = new[] { new List<int>(), new List<int>(), new List<int>() };
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (x >= band && x < w - band && y >= band && y < h - band) { x = w - band - 1; continue; }
                    int i = (y * w + x) * 4;
                    if (p[i + 3] < 200) continue;
                    int d = p[i + main] - Math.Max(p[i + o1], p[i + o2]);
                    if (d > 30)
                    {
                        found.Add(d);
                        for (int c = 0; c < 3; c++) channels[c].Add(p[i + c]);
                    }
                }
            if (found.Count >= 20)
            {
                found.Sort();
                strength = found[found.Count / 2];
                back = channels.Select(list => { list.Sort(); return list[list.Count / 2]; }).ToArray();
            }
            else strength = main == 1 ? 110 : 120;    // a standard green or blue screen
        }
        strength = Math.Max(30, strength);
        var keyed = new bool[w * h];
        Parallel.For(0, h, y =>
        {
            Span<double> v = stackalloc double[3];
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                int rest = Math.Max(p[i + o1], p[i + o2]), d = p[i + main] - rest;
                if (d <= 0) continue;
                double ratio = d / (double)strength, u = Math.Clamp((ratio - 0.2) / 0.3, 0, 1);
                double keep = 1 - u * u * (3 - 2 * u);
                p[i + 3] = (byte)Math.Round(p[i + 3] * keep);
                keyed[y * w + x] = keep < 1;
                if (keep <= 0) continue;
                // An edge pixel is part subject, part background: the background's share is taken out, so the edge
                // shows the subject's own colour rather than a rim of green.
                for (int c = 0; c < 3; c++)
                    v[c] = back is null || keep >= 1 ? p[i + c] : Math.Clamp((p[i + c] - (1 - keep) * back[c]) / keep, 0, 255);
                // The spill taken out: the key channel no higher than the average of the other two.
                v[main] = Math.Min(v[main], (v[o1] + v[o2]) / 2);
                for (int c = 0; c < 3; c++) p[i + c] = (byte)Math.Round(v[c]);
            }
        });
        TakeSpillOffEdges(p, w, h, keyed, main, o1, o2);
    }

    /// <summary>
    /// Spill also tints the subject's edge where it is not green (or blue) enough to be keyed: a tan rim on an orange
    /// shirt, say. Within two pixels of the keyed background the key channel is held to the average of the other two.
    /// Further in it is left alone, so a yellow or green part of the subject keeps its colour.
    /// </summary>
    private static void TakeSpillOffEdges(byte[] p, int w, int h, bool[] keyed, int main, int o1, int o2)
    {
        const int Reach = 2;
        // Near a keyed pixel along the row, then along the column: the 5 by 5 square around each pixel, in two passes.
        var alongRow = new bool[w * h];
        Parallel.For(0, h, y =>
        {
            int row = y * w, last = -Reach - 1;
            for (int x = 0; x < w + Reach; x++)
            {
                if (x < w && keyed[row + x]) last = x;
                int at = x - Reach;
                if (at >= 0 && at < w) alongRow[row + at] = x - last <= 2 * Reach;
            }
        });
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int k = y * w + x;
                if (keyed[k]) continue;
                bool near = false;
                for (int dy = Math.Max(0, y - Reach); dy <= Math.Min(h - 1, y + Reach) && !near; dy++) near = alongRow[dy * w + x];
                if (!near) continue;
                int i = k * 4, average = (p[i + o1] + p[i + o2]) / 2;
                if (p[i + main] > average) p[i + main] = (byte)average;
            }
        });
    }

    /// <summary>
    /// Sets exposure and white balance automatically, as a camera app does, for a picture from a webcam or phone: the
    /// average colour of the mid-tones is made grey (most of the way, so a scene's own colour is not lost), a picture
    /// that is too dark or too bright is brought towards the middle, and a washed-out one gets its black and white back.
    /// A picture that is already well exposed and balanced is left almost as it is. See-through parts are not counted.
    /// </summary>
    public static void AutoColour(byte[] p, int w, int h)
    {
        int count = w * h, step = Math.Max(1, count / 1_000_000), n = 0;
        var linear = new double[256];
        for (int v = 0; v < 256; v++) linear[v] = Looks.ToLinear(v / 255.0);
        // White balance: the average light of the mid-tones (in linear light) made grey.
        double sr = 0, sg = 0, sb = 0;
        for (int k = 0; k < count; k += step)
        {
            int i = k * 4;
            if (p[i + 3] < 200) continue;
            int b = p[i], g = p[i + 1], r = p[i + 2];
            int l = (54 * r + 183 * g + 19 * b) >> 8;
            if (l is < 20 or > 235) continue;
            sr += linear[r];
            sg += linear[g];
            sb += linear[b];
            n++;
        }
        if (n < 100) return;
        double Partial(double gain) => 1 + 0.85 * (Math.Clamp(gain, 0.6, 1.6) - 1);
        double gr = Partial(sg / Math.Max(1e-9, sr)), gb = Partial(sg / Math.Max(1e-9, sb));
        double y = 0.2126 * gr + 0.7152 + 0.0722 * gb;
        (gr, double gg, gb) = (gr / y, 1 / y, gb / y);
        double[] Balanced(double gain) => Enumerable.Range(0, 256).Select(v => Looks.ToEncoded(Math.Min(1, linear[v] * gain)) * 255).ToArray();
        double[] br = Balanced(gr), bg = Balanced(gg), bb = Balanced(gb);
        // Levels, once balanced: black from the darkest channel of each pixel, white from the brightest (so no colour
        // that already reaches black or white is clipped), and where the middle of the brightness lies.
        var darkest = new long[256];
        var brightest = new long[256];
        var bright = new long[256];
        for (int k = 0; k < count; k += step)
        {
            int i = k * 4;
            if (p[i + 3] < 200) continue;
            double r = br[p[i + 2]], g = bg[p[i + 1]], b = bb[p[i]];
            darkest[(int)Math.Min(r, Math.Min(g, b))]++;
            brightest[(int)Math.Max(r, Math.Max(g, b))]++;
            bright[(int)(0.2126 * r + 0.7152 * g + 0.0722 * b)]++;
        }
        long total = bright.Sum();
        int Percentile(long[] hist, double share)
        {
            long want = (long)Math.Ceiling(share * total), seen = 0;
            for (int v = 0; v < 256; v++) if ((seen += hist[v]) >= want) return v;
            return 255;
        }
        int lo = Percentile(darkest, 0.005), hi = Percentile(brightest, 0.995), middle = Percentile(bright, 0.5);
        double black = lo > 8 ? Math.Min(lo, 40) : 0, white = hi < 245 ? Math.Max(hi, 180) : 255;
        double stretch = 255 / (white - black);
        if (stretch > 1.6)
        {
            double mid = (white + black) / 2, half = 255 / 1.6 / 2;
            (black, stretch) = (mid - half, 1.6);
        }
        // Too dark or too bright overall: the middle is brought towards the middle (within 35% to 60%), no further.
        double median = Math.Clamp((middle - black) * stretch / 255, 0.01, 0.99);
        double gamma = Math.Clamp(Math.Log(Math.Clamp(median, 0.35, 0.6)) / Math.Log(median), 0.6, 1.6);
        byte[] Curve(double[] balanced)
        {
            var c = new byte[256];
            for (int v = 0; v < 256; v++) c[v] = (byte)Math.Round(255 * Math.Pow(Math.Clamp((balanced[v] - black) * stretch / 255, 0, 1), gamma));
            return c;
        }
        byte[] cr = Curve(br), cg = Curve(bg), cb = Curve(bb);
        for (int k = 0; k < count; k++)
        {
            int i = k * 4;
            p[i] = cb[p[i]];
            p[i + 1] = cg[p[i + 1]];
            p[i + 2] = cr[p[i + 2]];
        }
    }
}

/// <summary>
/// Where text is safe on a frame. Titles: 5% in from every edge (the middle 90%, the broadcast "title safe" rule), so
/// no screen or player cuts them off. Vertical videos: video sites also draw their own text and buttons over the
/// top, the bottom and a column on the right (the share sizes are typical, not exact for every site).
/// </summary>
public static class SafeAreas
{
    public const double Margin = 0.05;

    /// <summary>On a vertical video: the bottom of the band covered at the top, the top of the band covered at the bottom, and the left of the buttons down the right (shares of the frame).</summary>
    public const double VerticalTop = 0.12, VerticalBottom = 0.8, VerticalButtons = 0.86, VerticalButtonsFrom = 0.45;

    public static (double X, double Y, double Width, double Height) Title(int width, int height) =>
        (width * Margin, height * Margin, width * (1 - 2 * Margin), height * (1 - 2 * Margin));

    /// <summary>The parts of a vertical video (taller than wide) that video sites cover; none on other shapes.</summary>
    public static IReadOnlyList<(string Name, double X, double Y, double Width, double Height)> Covered(int width, int height) =>
        height <= width ? Array.Empty<(string, double, double, double, double)>() : new[]
        {
            ("the top band", 0.0, 0.0, (double)width, height * VerticalTop),
            ("the bottom band", 0.0, height * VerticalBottom, (double)width, height * (1 - VerticalBottom)),
            ("the buttons on the right", width * VerticalButtons, height * VerticalButtonsFrom, width * (1 - VerticalButtons), height * (VerticalBottom - VerticalButtonsFrom)),
        };

    /// <summary>Why a piece of text at this place is not safe, or null when it is.</summary>
    public static string? Problem(double x, double y, double w, double h, int width, int height)
    {
        foreach (var c in Covered(width, height))
            if (x < c.X + c.Width && x + w > c.X && y < c.Y + c.Height && y + h > c.Y) return "reaches into " + c.Name + " that video sites cover on vertical videos";
        var t = Title(width, height);
        // Half a pixel of leeway for letters' soft edges.
        if (x < t.X - 0.5 || y < t.Y - 0.5 || x + w > t.X + t.Width + 0.5 || y + h > t.Y + t.Height + 0.5) return "reaches into the outer 5% of the frame";
        return null;
    }
}
