using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Media;

namespace ClickTrail.Windows;

/// <summary>
/// Emoji in colour. The drawing engine here draws every glyph in one colour, so an emoji would come out as a flat
/// shape. The emoji font on this computer keeps each emoji as layers, each with its own colour (its COLR and CPAL
/// tables): this reads them once and draws the layers one over another, as the emoji is meant to look.
/// </summary>
internal sealed class ColourEmoji
{
    /// <summary>The emoji font, or null when this computer has none with colour layers.</summary>
    public static ColourEmoji? Font => Loaded.Value;

    private static readonly Lazy<ColourEmoji?> Loaded = new(() =>
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "seguiemj.ttf");
            return File.Exists(path) ? new ColourEmoji(path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or ArgumentException or FileFormatException)
        {
            return null;
        }
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The font family to set text in, so emoji take their own width.</summary>
    public FontFamily Family { get; } = new("Segoe UI Emoji");

    private readonly GlyphTypeface _face;
    private readonly Dictionary<ushort, (int First, int Count)> _bases = new();
    private readonly (ushort Glyph, ushort Palette)[] _layers;
    private readonly Color[] _palette;
    private readonly ConcurrentDictionary<(ushort Glyph, int Quarter, uint Ink), Drawing> _drawn = new();
    /// <summary>Frames are drawn on several threads at once; the font is read by one at a time.</summary>
    private readonly object _reading = new();

    private ColourEmoji(string path)
    {
        _face = new GlyphTypeface(new Uri(path));
        using var fs = File.OpenRead(path);
        var tables = Tables(fs);
        if (!tables.TryGetValue("COLR", out var colr) || !tables.TryGetValue("CPAL", out var cpal))
            throw new InvalidDataException("The emoji font has no colour layers.");

        var c = Read(fs, colr.Offset, colr.Length);
        int bases = BinaryPrimitives.ReadUInt16BigEndian(c.AsSpan(2));
        int basesAt = (int)BinaryPrimitives.ReadUInt32BigEndian(c.AsSpan(4));
        int layersAt = (int)BinaryPrimitives.ReadUInt32BigEndian(c.AsSpan(8));
        int layers = BinaryPrimitives.ReadUInt16BigEndian(c.AsSpan(12));
        if (basesAt + bases * 6 > c.Length || layersAt + layers * 4 > c.Length) throw new InvalidDataException("The emoji font's colour layers are cut short.");
        for (int i = 0; i < bases; i++)
        {
            int p = basesAt + i * 6;
            _bases[BinaryPrimitives.ReadUInt16BigEndian(c.AsSpan(p))] =
                (BinaryPrimitives.ReadUInt16BigEndian(c.AsSpan(p + 2)), BinaryPrimitives.ReadUInt16BigEndian(c.AsSpan(p + 4)));
        }
        _layers = new (ushort, ushort)[layers];
        for (int i = 0; i < layers; i++)
        {
            int p = layersAt + i * 4;
            _layers[i] = (BinaryPrimitives.ReadUInt16BigEndian(c.AsSpan(p)), BinaryPrimitives.ReadUInt16BigEndian(c.AsSpan(p + 2)));
        }

        var pal = Read(fs, cpal.Offset, cpal.Length);
        int entries = BinaryPrimitives.ReadUInt16BigEndian(pal.AsSpan(2));
        int records = BinaryPrimitives.ReadUInt16BigEndian(pal.AsSpan(6));
        int recordsAt = (int)BinaryPrimitives.ReadUInt32BigEndian(pal.AsSpan(8));
        int firstOfPalette0 = BinaryPrimitives.ReadUInt16BigEndian(pal.AsSpan(12));
        if (recordsAt + records * 4 > pal.Length || firstOfPalette0 + entries > records) throw new InvalidDataException("The emoji font's colours are cut short.");
        _palette = new Color[entries];
        for (int i = 0; i < entries; i++)
        {
            int p = recordsAt + (firstOfPalette0 + i) * 4;
            _palette[i] = Color.FromArgb(pal[p + 3], pal[p + 2], pal[p + 1], pal[p]);   // stored blue, green, red, alpha
        }
    }

    /// <summary>The emoji's glyph when the font has it in colour; null otherwise.</summary>
    public ushort? Glyph(int codepoint)
    {
        lock (_reading) return _face.CharacterToGlyphMap.TryGetValue(codepoint, out var g) && _bases.ContainsKey(g) ? g : null;
    }

    /// <summary>
    /// The emoji's layers at <paramref name="size"/>, its baseline at y = 0 and its left edge at x = 0;
    /// <paramref name="ink"/> is the colour of layers meant to take the text's colour. Made once per glyph and size.
    /// </summary>
    public Drawing Layers(ushort glyph, double size, Color ink)
    {
        int quarter = (int)Math.Round(size * 4);
        uint key = (uint)(ink.A << 24 | ink.R << 16 | ink.G << 8 | ink.B);
        if (_drawn.TryGetValue((glyph, quarter, key), out var known)) return known;
        lock (_reading) return _drawn.GetOrAdd((glyph, quarter, key), k =>
        {
            double em = k.Quarter / 4.0;
            var group = new DrawingGroup();
            var (first, count) = _bases[k.Glyph];
            for (int i = first; i < first + count && i < _layers.Length; i++)
            {
                var (g, palette) = _layers[i];
                var colour = palette == 0xFFFF ? ink : palette < _palette.Length ? _palette[palette] : ink;
                var run = new GlyphRun(_face, 0, false, em, 1.0f, new[] { g }, new Point(0, 0),
                    new[] { _face.AdvanceWidths.TryGetValue(g, out var a) ? a * em : em }, null, null, null, null, null, null);
                var brush = new SolidColorBrush(colour);
                brush.Freeze();
                group.Children.Add(new GlyphRunDrawing(brush, run));
            }
            group.Freeze();
            return group;
        });
    }

    private static Dictionary<string, (long Offset, int Length)> Tables(Stream fs)
    {
        var head = Read(fs, 0, 12);
        long at = 0;
        if (head.AsSpan(0, 4).SequenceEqual("ttcf"u8))
        {
            at = BinaryPrimitives.ReadUInt32BigEndian(Read(fs, 12, 4));
            head = Read(fs, at, 12);
        }
        int count = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(4));
        var records = Read(fs, at + 12, count * 16);
        var tables = new Dictionary<string, (long, int)>();
        for (int i = 0; i < count; i++)
        {
            var r = records.AsSpan(i * 16);
            tables[System.Text.Encoding.ASCII.GetString(r[..4])] = (BinaryPrimitives.ReadUInt32BigEndian(r[8..]), (int)BinaryPrimitives.ReadUInt32BigEndian(r[12..]));
        }
        return tables;
    }

    private static byte[] Read(Stream fs, long offset, int length)
    {
        if (length is < 0 or > 64 << 20 || offset < 0 || offset + length > fs.Length) throw new InvalidDataException("A table of the emoji font is outside the file.");
        var b = new byte[length];
        fs.Position = offset;
        fs.ReadExactly(b);
        return b;
    }
}
