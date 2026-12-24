using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Export;

namespace ClickTrail.Windows;

/// <summary>A 3D scene as a moving picture that goes round and round, for notes and pages: a PNG that moves (its background can be clear) or a GIF.</summary>
public sealed partial class VideoWriter
{
    /// <summary>The longer side of a loop, in pixels: clear in notes, and not too large a file.</summary>
    private const int LoopSide = 800;

    private byte[] LoopPicture(VideoComposition composition, RecordingSession? session, IReadOnlyDictionary<int, string> screenshots, PictureWanted wanted, double seconds, List<string> notes, CancellationToken ct)
    {
        if (seconds is < 1 or > 20) throw new ArgumentException("A loop takes 1 to 20 seconds to go round.");
        var c = Bare(composition, wanted);
        var scene = c.Scenes[wanted.Scene - 1];
        SolidLoops.Make(scene, seconds);
        c.Scenes.Clear();
        c.Scenes.Add(scene);
        var (cw, ch) = c.Size;
        double small = Math.Min(1, LoopSide / (double)Math.Max(cw, ch));
        (c.Canvas.Width, c.Canvas.Height, c.Canvas.Fps) = ((int)(cw * small / 2) * 2, (int)(ch * small / 2) * 2, 30);

        using var ready = PrepareQuietly(c, session, screenshots, notes, null, ct).Ready;
        using var drawer = ready.Drawer();
        drawer.ReuseRepeats = false;
        // A GIF counts in hundredths of a second: ten pictures a second for it, fifteen for a PNG.
        int every = wanted.Gif ? 3 : 2, count = Math.Max(2, (int)Math.Round(seconds * 30 / every));
        var (w, h) = c.Size;
        var frames = new List<byte[]>();
        int left = w, top = h, right = 0, bottom = 0;
        for (int k = 0; k < count; k++)
        {
            ct.ThrowIfCancellationRequested();
            var pixels = drawer.RenderAsync((int)(SolidLoops.Begins * 30) + k * every).GetAwaiter().GetResult();
            frames.Add((byte[])pixels.Clone());
            for (int y = 0; y < h; y++)
            {
                var row = pixels.AsSpan(y * w * 4, w * 4);
                int from = 0, to = w - 1;
                while (from < w && row[from * 4 + 3] < 4) from++;
                if (from == w) continue;
                while (row[to * 4 + 3] < 4) to--;
                (left, right, top, bottom) = (Math.Min(left, from), Math.Max(right, to + 1), Math.Min(top, y), y + 1);
            }
        }
        if (right <= left) throw new InvalidDataException($"Scene {wanted.Scene} shows nothing to save.");
        // A little air round it, and nothing more.
        int air = Math.Min(w, h) / 40;
        (left, top, right, bottom) = (Math.Max(0, left - air), Math.Max(0, top - air), Math.Min(w, right + air), Math.Min(h, bottom + air));
        int pw = (right - left) / 2 * 2, ph = (bottom - top) / 2 * 2;
        (int R, int G, int B)? behind = wanted.Clear && !wanted.Gif ? null : Colour.Parse(c.Canvas.Background) is { } rgb ? ((int)rgb.R, (int)rgb.G, (int)rgb.B) : (255, 255, 255);

        using var made = new MemoryStream();
        var gif = wanted.Gif ? new AnimatedGif(made, pw, ph) : null;
        var png = wanted.Gif ? null : new MovingPng(made, pw, ph, count, 30 / every);
        foreach (var frame in frames)
        {
            ct.ThrowIfCancellationRequested();
            var cut = new byte[pw * ph * 4];
            for (int y = 0; y < ph; y++) frame.AsSpan(((top + y) * w + left) * 4, pw * 4).CopyTo(cut.AsSpan(y * pw * 4));
            if (behind is { } b)
                for (int i = 0; i < cut.Length; i += 4)
                {
                    int rest = 255 - cut[i + 3];
                    (cut[i], cut[i + 1], cut[i + 2], cut[i + 3]) = ((byte)(cut[i] + b.B * rest / 255), (byte)(cut[i + 1] + b.G * rest / 255), (byte)(cut[i + 2] + b.R * rest / 255), 255);
                }
            gif?.AddFrame(cut, every * 100 / 30);
            png?.AddFrame(cut);
        }
        gif?.Finish();
        png?.Finish();
        return made.ToArray();
    }
}

/// <summary>A PNG with several pictures that follow each other for ever. Only the part of a picture that changed is written, so what stands still costs nothing.</summary>
internal sealed class MovingPng
{
    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(n => { uint c = (uint)n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; return c; }).ToArray();

    private readonly Stream _out;
    private readonly int _w, _h, _perSecond;
    private int _number;
    private byte[]? _before;

    public MovingPng(Stream destination, int width, int height, int count, int perSecond)
    {
        (_out, _w, _h, _perSecond) = (destination, width, height, perSecond);
        _out.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, width);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), height);
        (head[8], head[9]) = (8, 6);
        Chunk("IHDR", head);
        var plays = new byte[8];
        BinaryPrimitives.WriteInt32BigEndian(plays, count);
        Chunk("acTL", plays);
    }

    /// <param name="bgra">Its pixels, blue, green, red and how solid they are, colours already dimmed by that.</param>
    public void AddFrame(byte[] bgra)
    {
        // Straight colours, as a PNG has them.
        var now = new byte[bgra.Length];
        for (int i = 0; i < bgra.Length; i += 4)
        {
            int a = bgra[i + 3];
            if (a == 0) continue;
            (now[i], now[i + 1], now[i + 2], now[i + 3]) = ((byte)Math.Min(255, (bgra[i + 2] * 255 + a / 2) / a), (byte)Math.Min(255, (bgra[i + 1] * 255 + a / 2) / a), (byte)Math.Min(255, (bgra[i] * 255 + a / 2) / a), (byte)a);
        }
        var (x, y, w, h) = _before is null ? (0, 0, _w, _h) : Changed(_before, now);
        var control = new byte[26];
        void Int(int at, int v) => BinaryPrimitives.WriteInt32BigEndian(control.AsSpan(at), v);
        Int(0, _number++); Int(4, w); Int(8, h); Int(12, x); Int(16, y);
        BinaryPrimitives.WriteInt16BigEndian(control.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16BigEndian(control.AsSpan(22), (short)_perSecond);
        Chunk("fcTL", control);
        var data = Packed(now, x, y, w, h);
        if (_before is null) Chunk("IDAT", data);
        else
        {
            var numbered = new byte[data.Length + 4];
            BinaryPrimitives.WriteInt32BigEndian(numbered, _number++);
            data.CopyTo(numbered, 4);
            Chunk("fdAT", numbered);
        }
        _before = now;
    }

    public void Finish() => Chunk("IEND", []);

    private (int X, int Y, int W, int H) Changed(byte[] before, byte[] now)
    {
        int left = _w, right = 0, top = _h, bottom = 0, stride = _w * 4;
        for (int y = 0; y < _h; y++)
        {
            var a = before.AsSpan(y * stride, stride);
            var b = now.AsSpan(y * stride, stride);
            int same = a.CommonPrefixLength(b);
            if (same == stride) continue;
            int last = stride - 1;
            while (a[last] == b[last]) last--;
            (left, right, top, bottom) = (Math.Min(left, same / 4), Math.Max(right, last / 4 + 1), Math.Min(top, y), y + 1);
        }
        return right == 0 ? (0, 0, 1, 1) : (left, top, right - left, bottom - top);
    }

    /// <summary>The rows, each told from what is beside or above it, in the way that leaves the smallest numbers.</summary>
    private byte[] Packed(byte[] now, int x, int y, int w, int h)
    {
        using var small = new MemoryStream();
        using (var zip = new ZLibStream(small, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            int bytes = w * 4;
            byte[] above = new byte[bytes], row = new byte[bytes], best = new byte[bytes + 1], tried = new byte[bytes + 1];
            for (int j = 0; j < h; j++)
            {
                now.AsSpan(((y + j) * _w + x) * 4, bytes).CopyTo(row);
                long least = long.MaxValue;
                for (int kind = 0; kind < 5; kind++)
                {
                    long sum = 0;
                    tried[0] = (byte)kind;
                    for (int i = 0; i < bytes; i++)
                    {
                        int a = i >= 4 ? row[i - 4] : 0, b = above[i], c = i >= 4 ? above[i - 4] : 0;
                        int guess = kind switch { 0 => 0, 1 => a, 2 => b, 3 => (a + b) / 2, _ => Nearest(a, b, c) };
                        byte left = (byte)(row[i] - guess);
                        tried[i + 1] = left;
                        sum += left < 128 ? left : 256 - left;
                    }
                    if (sum < least) { least = sum; (best, tried) = (tried, best); }
                }
                zip.Write(best);
                (above, row) = (row, above);
            }
        }
        return small.ToArray();
    }

    private static int Nearest(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private void Chunk(string kind, byte[] data)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        _out.Write(length);
        var name = System.Text.Encoding.ASCII.GetBytes(kind);
        _out.Write(name);
        _out.Write(data);
        uint c = uint.MaxValue;
        foreach (var part in new[] { name, data }) foreach (byte b in part) c = Table[(c ^ b) & 255] ^ (c >> 8);
        BinaryPrimitives.WriteUInt32BigEndian(length, ~c);
        _out.Write(length);
    }
}
