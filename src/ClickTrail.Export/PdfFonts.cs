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
    /// <summary>The font has no bold letters of its own: its letters are drawn with a thicker line.</summary>
    public virtual bool Thickened => false;
    /// <summary>The font has no slanted letters of its own: its letters are leaned over.</summary>
    public virtual bool Slanted => false;
}

/// <summary>Fonts for PDFs with text outside the Western European character set, in fallback order.</summary>
public interface IPdfFontProvider
{
    /// <param name="style">
    /// 0 regular, 1 bold, 2 italic, 3 code (a fixed-width face; the regular faces when there is none), and 4, 5, 6 regular,
    /// bold and italic of a serif face (the plain faces when there is none).
    /// </param>
    IReadOnlyList<PdfFontFace> Faces(int style);

    /// <summary>
    /// A line whose letters change with their neighbours or run from right to left, with every glyph in its place. Null when that cannot be
    /// worked out here: then the glyphs stand one after the other.
    /// </summary>
    /// <param name="rightToLeft">Whether the paragraph as a whole runs from right to left, as it does when it begins that way.</param>
    ShapedLine? Shape(string line, int style, bool rightToLeft) => null;
}

/// <summary>A glyph and its place in em: to the right from where the line begins, and up from its baseline.</summary>
public readonly record struct PlacedGlyph(ushort Glyph, double X, double Up);

/// <summary>Letters that are drawn together, with the text they stand for.</summary>
public sealed record GlyphCluster(PdfFontFace Face, IReadOnlyList<PlacedGlyph> Glyphs, string Text);

/// <summary>A line of glyphs as it is seen, from the left to the right. The width is in em.</summary>
public sealed record ShapedLine(IReadOnlyList<GlyphCluster> Clusters, double Width);

/// <summary>
/// Turns text into runs of glyphs, choosing for each character the first face that has it, measures them and writes
/// them as PDF text operators. It remembers every glyph used so only those are embedded, with a ToUnicode map so the
/// text can still be searched and copied.
/// </summary>
internal sealed class UnicodeText
{
    private readonly IReadOnlyList<PdfFontFace>[] _faces;
    private readonly Dictionary<PdfFontFace, (string Resource, Dictionary<ushort, string> Used)> _embedded = new();
    private readonly IPdfFontProvider _provider;
    private readonly bool _serif;
    private readonly Dictionary<(string Text, int Style, bool RightToLeft), ShapedLine?> _shaped = new();

    /// <summary>The document runs from right to left, because its language does: also its lines of numbers alone.</summary>
    public bool RightToLeft { get; init; }

    public UnicodeText(IPdfFontProvider provider, bool serif = false)
    {
        (_provider, _serif) = (provider, serif);
        _faces = new[] { provider.Faces(serif ? 4 : 0), provider.Faces(serif ? 5 : 1), provider.Faces(serif ? 6 : 2), provider.Faces(3) };
        if (serif) for (int i = 0; i < 3; i++) if (_faces[i].Count == 0) _faces[i] = provider.Faces(i);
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

    /// <summary>Whether a paragraph runs from right to left: it begins with such a letter, or has none and the document does.</summary>
    public bool FromRight(string paragraph) => Core.Text.Scripts.Direction(paragraph) is var to && (to < 0 || to == 0 && RightToLeft);

    /// <summary>The line as its script needs it; null when its glyphs can stand one after the other.</summary>
    private ShapedLine? Shaped(string text, int style, bool rightToLeft)
    {
        if (!rightToLeft && !Core.Text.Scripts.NeedShaping(text)) return null;
        if (_shaped.TryGetValue((text, style, rightToLeft), out var known)) return known;
        // Breaking lines measures many beginnings of the same paragraph; only the latest are worth keeping.
        if (_shaped.Count > 4000) _shaped.Clear();
        return _shaped[(text, style, rightToLeft)] = _provider.Shape(text, _serif && style < 3 ? style + 4 : style, rightToLeft);
    }

    public double Measure(string text, int style, double size)
    {
        if (Shaped(text, style, FromRight(text)) is { } line) return line.Width * size;
        double em = 0;
        foreach (var (face, glyphs) in Runs(text, style))
            foreach (var (g, _) in glyphs) em += g == 0 ? 0.5 : face.Advance(g);
        return em * size;
    }

    private (string Resource, Dictionary<ushort, string> Used) Embed(PdfFontFace face) => _embedded.TryGetValue(face, out var e) ? e
        : _embedded[face] = ("U" + (_embedded.Count + 1).ToString(CultureInfo.InvariantCulture), new Dictionary<ushort, string>());

    private static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Text operators for a shaped line: each glyph in its place, and where glyphs and letters do not go one by one, the text itself beside them.</summary>
    private string Show(ShapedLine line, double size, double x, double y)
    {
        // How far leaned letters go to the right for each unit up, and how much a line round the letters makes them bolder (in em).
        const double lean = 0.342, thicker = 0.03;
        var sb = new StringBuilder();
        PdfFontFace? face = null;
        double pen = 0, rise = 0;
        bool array = false, glyphs = false, thick = false, slanted = false;
        void Close()
        {
            if (glyphs) sb.Append('>');
            if (array) sb.Append("] TJ ");
            array = glyphs = false;
        }
        foreach (var cluster in line.Clusters)
        {
            var (resource, used) = Embed(cluster.Face);
            bool told = Tell(cluster, used);
            if (!ReferenceEquals(face, cluster.Face))
            {
                Close();
                sb.Append('/').Append(resource).Append(' ').Append(N(size)).Append(" Tf ");
                face = cluster.Face;
                if (face.Thickened != thick) sb.Append((thick = face.Thickened) ? $"2 Tr {N(size * thicker)} w " : "0 Tr ");
                if (face.Slanted != slanted)
                {
                    slanted = face.Slanted;
                    pen = cluster.Glyphs[0].X;
                    sb.Append("1 0 ").Append(slanted ? N(lean) : "0").Append(" 1 ").Append(N(x + pen * size)).Append(' ').Append(N(y)).Append(" Tm ");
                }
            }
            if (!told)
            {
                Close();
                sb.Append("/Span << /ActualText <FEFF").Append(Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(cluster.Text))).Append("> >> BDC ");
            }
            foreach (var g in cluster.Glyphs)
            {
                if (Math.Abs(g.Up - rise) > 0.0005)
                {
                    Close();
                    rise = g.Up;
                    sb.Append(N(rise * size)).Append(" Ts ");
                }
                if (!array) sb.Append('[');
                array = true;
                if (Math.Abs(g.X - pen) > 0.0005)
                {
                    if (glyphs) sb.Append("> ");
                    glyphs = false;
                    sb.Append(N((pen - g.X) * 1000)).Append(' ');
                }
                if (!glyphs) sb.Append('<');
                glyphs = true;
                sb.Append(g.Glyph.ToString("X4", CultureInfo.InvariantCulture));
                pen = g.X + cluster.Face.Advance(g.Glyph);
            }
            if (!told)
            {
                Close();
                sb.Append("EMC ");
            }
        }
        Close();
        if (rise != 0) sb.Append("0 Ts ");
        if (thick) sb.Append("0 Tr ");
        return sb.ToString();
    }

    /// <summary>Notes what the glyphs stand for. False when that does not give the cluster's text back, so that the text has to be written beside them.</summary>
    private static bool Tell(GlyphCluster cluster, Dictionary<ushort, string> used)
    {
        // A glyph without a text is noted too: it has to be in the file.
        void Note(ushort glyph, string text)
        {
            if (glyph != 0 && (!used.TryGetValue(glyph, out var known) || known.Length == 0)) used[glyph] = text;
        }
        if (cluster.Glyphs is [var one])
        {
            Note(one.Glyph, cluster.Text);
            return one.Glyph != 0 && used[one.Glyph] == cluster.Text;
        }
        // Several glyphs: each letter that has one of them for itself gets it, and the first glyph that is left stands for the rest.
        string left = cluster.Text;
        var free = new List<ushort>();
        foreach (var g in cluster.Glyphs)
        {
            var own = left.EnumerateRunes().Where(r => cluster.Face.Glyph(r.Value) == g.Glyph).Select(r => r.ToString()).FirstOrDefault();
            if (own is null) { free.Add(g.Glyph); continue; }
            left = left.Remove(left.IndexOf(own, StringComparison.Ordinal), own.Length);
            Note(g.Glyph, own);
        }
        for (int i = 0; i < free.Count; i++) Note(free[i], i == 0 ? left : "");
        return false;
    }

    /// <summary>Text operators for one line: a font switch and a hex glyph string per run.</summary>
    /// <param name="x">Where the line begins, with <paramref name="y"/>, from the bottom left corner of the page.</param>
    /// <param name="rightToLeft">Whether its paragraph runs from right to left, where the line itself does not show it.</param>
    public string Show(string text, int style, double size, double x, double y, bool? rightToLeft = null)
    {
        if (Shaped(text, style, rightToLeft ?? FromRight(text)) is { } line) return Show(line, size, x, y);
        var sb = new StringBuilder();
        foreach (var (face, glyphs) in Runs(text, style))
        {
            var e = Embed(face);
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
        var mapped = used.Where(p => p.Value.Length > 0).OrderBy(p => p.Key).ToList();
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
