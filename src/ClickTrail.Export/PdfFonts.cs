using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace ClickTrail.Export;

/// <summary>One installed font that can be embedded in a PDF (glyph lookup, widths, a subset of its file).</summary>
public abstract class PdfFontFace
{
    /// <summary>A PDF name for the font, letters and digits only (for example "SegoeUI-Bold").</summary>
    public abstract string Name { get; }
    /// <summary>The glyph for a Unicode code point, or null when the font has none.</summary>
    public abstract ushort? Glyph(int codePoint);
    /// <summary>Advance width of a glyph in em (1.0 = the font size).</summary>
    public abstract double Advance(ushort glyph);
    public abstract double Ascent { get; }
    public abstract double Descent { get; }
    /// <summary>A font file holding at least these glyphs, with their glyph numbers unchanged.</summary>
    public abstract byte[] Subset(IReadOnlyCollection<ushort> glyphs);
}

/// <summary>Fonts for PDFs with text outside the Western European character set, in fallback order.</summary>
public interface IPdfFontProvider
{
    /// <param name="style">0 regular, 1 bold, 2 italic, 3 code (a fixed-width face; the regular faces when there is none).</param>
    IReadOnlyList<PdfFontFace> Faces(int style);
}

/// <summary>
/// Turns text into runs of glyphs, choosing for each character the first face that has it, measures them and writes
/// them as PDF text operators. It remembers every glyph used so only those are embedded, with a ToUnicode map so the
/// text can still be searched and copied.
/// </summary>
internal sealed class UnicodeText
{
    private readonly IReadOnlyList<PdfFontFace>[] _faces;
    private readonly Dictionary<PdfFontFace, (string Resource, Dictionary<ushort, string> Used)> _embedded = new();

    public UnicodeText(IPdfFontProvider provider)
    {
        _faces = new[] { provider.Faces(0), provider.Faces(1), provider.Faces(2), provider.Faces(3) };
        for (int i = 1; i < 4; i++) if (_faces[i].Count == 0) _faces[i] = _faces[0];
    }

    public bool Usable => _faces[0].Count > 0;

    public IReadOnlyDictionary<PdfFontFace, (string Resource, Dictionary<ushort, string> Used)> Embedded => _embedded;

    private (PdfFontFace Face, ushort Glyph) Pick(int style, int codePoint)
    {
        foreach (var f in _faces[style])
            if (f.Glyph(codePoint) is { } g && g != 0) return (f, g);
        // Not in the chosen style: try the regular faces, then show the first face's empty box.
        foreach (var f in _faces[0])
            if (f.Glyph(codePoint) is { } g && g != 0) return (f, g);
        return (_faces[style][0], 0);
    }

    private IEnumerable<(PdfFontFace Face, List<(ushort Glyph, string Text)> Glyphs)> Runs(string text, int style)
    {
        PdfFontFace? face = null;
        List<(ushort, string)>? run = null;
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format) continue;
            var (f, g) = Pick(style, rune.Value);
            if (!ReferenceEquals(f, face))
            {
                if (face is not null && run is { Count: > 0 }) yield return (face, run);
                face = f;
                run = new List<(ushort, string)>();
            }
            run!.Add((g, rune.ToString()));
        }
        if (face is not null && run is { Count: > 0 }) yield return (face, run);
    }

    public double Measure(string text, int style, double size)
    {
        double em = 0;
        foreach (var (face, glyphs) in Runs(text, style))
            foreach (var (g, _) in glyphs) em += g == 0 ? 0.5 : face.Advance(g);
        return em * size;
    }

    /// <summary>Text operators for one line: a font switch and a hex glyph string per run.</summary>
    public string Show(string text, int style, double size)
    {
        var sb = new StringBuilder();
        foreach (var (face, glyphs) in Runs(text, style))
        {
            if (!_embedded.TryGetValue(face, out var e))
                _embedded[face] = e = ("U" + (_embedded.Count + 1).ToString(CultureInfo.InvariantCulture), new Dictionary<ushort, string>());
            sb.Append('/').Append(e.Resource).Append(' ').Append(size.ToString("0.###", CultureInfo.InvariantCulture)).Append(" Tf <");
            foreach (var (g, t) in glyphs)
            {
                sb.Append(g.ToString("X4", CultureInfo.InvariantCulture));
                if (g != 0) e.Used.TryAdd(g, t);
            }
            sb.Append("> Tj ");
        }
        return sb.ToString();
    }

    /// <summary>
    /// The PDF objects for one embedded face, in order: the font file, the descriptor, the CID font, the ToUnicode
    /// map and the Type 0 font. <paramref name="first"/> is the object number the first one will get; the Type 0 font
    /// (the one pages refer to) is the last.
    /// </summary>
    public static List<byte[]> Objects(PdfFontFace face, IReadOnlyDictionary<ushort, string> used, int first, int index)
    {
        var glyphs = used.Keys.Append((ushort)0).Distinct().OrderBy(g => g).ToList();
        var file = face.Subset(glyphs);
        var tag = new string(Enumerable.Range(0, 6).Select(i => (char)('A' + (index * 7 + i * 3) % 26)).ToArray());
        var name = tag + "+" + face.Name;
        int fileObj = first, descriptorObj = first + 1, cidObj = first + 2, toUnicodeObj = first + 3;
        string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        var compressed = Compress(file);
        var fontFile = Join(Encoding.ASCII.GetBytes($"<< /Length {compressed.Length} /Length1 {file.Length} /Filter /FlateDecode >>\nstream\n"),
            compressed, Encoding.ASCII.GetBytes("\nendstream"));
        var descriptor = Encoding.ASCII.GetBytes(
            $"<< /Type /FontDescriptor /FontName /{name} /Flags 32 /FontBBox [-500 {N(-face.Descent * 1000)} 2000 {N(face.Ascent * 1000)}] " +
            $"/ItalicAngle 0 /Ascent {N(face.Ascent * 1000)} /Descent {N(-face.Descent * 1000)} /CapHeight {N(face.Ascent * 700)} /StemV 80 " +
            $"/FontFile2 {fileObj} 0 R >>");
        var widths = new StringBuilder();
        foreach (var g in glyphs) widths.Append(g).Append(" [").Append(N(face.Advance(g) * 1000)).Append("] ");
        var cid = Encoding.ASCII.GetBytes(
            $"<< /Type /Font /Subtype /CIDFontType2 /BaseFont /{name} /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> " +
            $"/FontDescriptor {descriptorObj} 0 R /CIDToGIDMap /Identity /DW 1000 /W [{widths}] >>");

        var cmap = new StringBuilder();
        cmap.Append("/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def ")
            .Append("/CMapName /Adobe-Identity-UCS def /CMapType 2 def 1 begincodespacerange <0000> <FFFF> endcodespacerange\n");
        var mapped = used.OrderBy(p => p.Key).ToList();
        for (int i = 0; i < mapped.Count; i += 100)
        {
            var chunk = mapped.Skip(i).Take(100).ToList();
            cmap.Append(chunk.Count).Append(" beginbfchar\n");
            foreach (var (g, t) in chunk)
                cmap.Append('<').Append(g.ToString("X4", CultureInfo.InvariantCulture)).Append("> <")
                    .Append(Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(t))).Append(">\n");
            cmap.Append("endbfchar\n");
        }
        cmap.Append("endcmap CMapName currentdict /CMap defineresource pop end end");
        var cmapBytes = Compress(Encoding.ASCII.GetBytes(cmap.ToString()));
        var toUnicode = Join(Encoding.ASCII.GetBytes($"<< /Length {cmapBytes.Length} /Filter /FlateDecode >>\nstream\n"), cmapBytes,
            Encoding.ASCII.GetBytes("\nendstream"));
        var type0 = Encoding.ASCII.GetBytes(
            $"<< /Type /Font /Subtype /Type0 /BaseFont /{name} /Encoding /Identity-H /DescendantFonts [{cidObj} 0 R] /ToUnicode {toUnicodeObj} 0 R >>");
        return new List<byte[]> { fontFile, descriptor, cid, toUnicode, type0 };
    }

    private static byte[] Compress(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(data);
        return ms.ToArray();
    }

    private static byte[] Join(params byte[][] parts)
    {
        var result = new byte[parts.Sum(p => p.Length)];
        int at = 0;
        foreach (var p in parts) { Buffer.BlockCopy(p, 0, result, at, p.Length); at += p.Length; }
        return result;
    }
}
