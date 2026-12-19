using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using ClickTrail.Core.Model;
using ClickTrail.Core.Text;

namespace ClickTrail.Export;

/// <summary>
/// Writes the guide as a PDF (A4) with no third-party library: title, introduction, recording facts, then per step a
/// heading, the action, the note, the screenshot scaled to the page width (never split across pages) and the additional
/// details directly under it, with page numbers. Western European text uses the standard PDF fonts (nothing embedded);
/// when the guide has other scripts and a font provider is given, the installed fonts that have them are embedded (only
/// the glyphs used), so every language prints. PNG screenshots are decoded and stored losslessly (Flate);
/// JPEG screenshots are embedded as they are (DCT).
/// </summary>
public static class PdfDocumentWriter
{
    private const double PageWidth = 595.28, PageHeight = 841.89, Margin = 48;
    private static readonly Encoding WinAnsi;

    static PdfDocumentWriter()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        WinAnsi = Encoding.GetEncoding(1252, new EncoderReplacementFallback("?"), DecoderFallback.ReplacementFallback);
        StrictWinAnsi = Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    public static void Write(Stream destination, RecordingSession session, IReadOnlyDictionary<int, string> screenshots,
        IReadOnlyDictionary<int, string>? missingNotes = null, CancellationToken ct = default, IProgress<int>? progress = null,
        IPdfFontProvider? fonts = null)
    {
        UnicodeText? unicode = null;
        if (fonts is not null && NeedsUnicode(session))
        {
            var engine = new UnicodeText(fonts);
            if (engine.Usable) unicode = engine;
        }
        var pdf = new PdfBuilder(unicode);
        var layout = new Layout(pdf, unicode);
        var accent = (0.0, 0.243, 0.573);
        var muted = (0.36, 0.36, 0.36);
        var black = (0.1, 0.1, 0.1);

        if (screenshots.TryGetValue(0, out var logoPath))
        {
            try { layout.Logo(RgbImage.FromFile(File.ReadAllBytes(logoPath))); }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException) { }
        }
        layout.Text(session.DisplayTitle, Font.Bold, 22, accent, after: 4);
        if (session.Author is { Length: > 0 } a) layout.Text("By " + a, Font.Regular, 10.5, muted, after: 6);
        if (session.Summary is { Length: > 0 } summary) layout.Text(summary, Font.Regular, 10.5, black, after: 8);
        var facts = StepDetails.ForRecording(session).Select(f => f.Label + ": " + f.Value).Append("Steps: " + session.Steps.Count);
        layout.Text(string.Join("     ", facts), Font.Regular, 8.5, muted, after: 14);

        int done = 0;
        foreach (var s in session.Steps.OrderBy(s => s.Number))
        {
            ct.ThrowIfCancellationRequested();
            layout.EnsureSpace(60);
            layout.Rule();
            layout.Text($"Step {s.Number} — {StepText.Heading(s)}", Font.Bold, 13, black, after: 4);
            if (s.IsNote)
            {
                layout.Note(s.Description, accent);
                continue;
            }
            if (s.Action != ActionKind.Comment) layout.Text(EnsurePeriod(s.Description), Font.Regular, 10.5, black, after: 4);
            if (s.Comment is { Length: > 0 } comment) layout.Note(comment, accent);

            RgbImage? image = null;
            if (screenshots.TryGetValue(s.Number, out var png))
            {
                try { image = RgbImage.FromFile(File.ReadAllBytes(png)); }
                catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    image = null; // a damaged screenshot must not stop the whole document
                }
            }
            if (image is not null)
            {
                layout.Image(image);
                if (s.RedactedAreas > 0) layout.Text("Parts of this screenshot were redacted.", Font.Italic, 10, muted, after: 2);
                progress?.Report(++done);
            }
            else if (png is not null)
            {
                layout.Text("The screenshot for this step could not be included (the image file is damaged).", Font.Italic, 10, muted, after: 4);
            }
            else
            {
                var reason = missingNotes is not null && missingNotes.TryGetValue(s.Number, out var n) ? n : StepText.ScreenshotUnavailableReason(s);
                layout.Text("No screenshot is available for this step. " + reason, Font.Italic, 10, muted, after: 4);
            }

            var details = StepDetails.For(s, session.StartedAt);
            if (details.Count > 0) layout.Details(details, muted, black);
            layout.Space(8);
        }
        layout.Finish(muted);
        pdf.Save(destination, session.DisplayTitle, session.Author);
    }

    /// <summary>
    /// A handout: a title, a line under it, then sections of short text and code. Code is set in a fixed-width font on
    /// a light band and kept as text, so it can be copied from the PDF.
    /// </summary>
    public static void WriteSheet(Stream destination, string title, string? subtitle, IReadOnlyList<Core.Video.SheetSection> sections,
        IPdfFontProvider? fonts = null, CancellationToken ct = default)
    {
        UnicodeText? unicode = null;
        bool Fits(string? s)
        {
            if (string.IsNullOrEmpty(s)) return true;
            try { StrictWinAnsi.GetBytes(s); return true; }
            catch (EncoderFallbackException) { return false; }
        }
        bool plain = Fits(title) && Fits(subtitle) && sections.All(x => Fits(x.Heading) && x.Items.All(i => Fits(i.Label) && Fits(i.Text) && Fits(i.Code)));
        if (fonts is not null && !plain)
        {
            var engine = new UnicodeText(fonts);
            if (engine.Usable) unicode = engine;
        }
        var pdf = new PdfBuilder(unicode);
        var layout = new Layout(pdf, unicode);
        var accent = (0.0, 0.243, 0.573);
        var muted = (0.36, 0.36, 0.36);
        var black = (0.1, 0.1, 0.1);
        layout.Text(title, Font.Bold, 22, accent, after: 2);
        if (subtitle is { Length: > 0 }) layout.Text(subtitle, Font.Regular, 11, muted, after: 10);
        foreach (var section in sections)
        {
            ct.ThrowIfCancellationRequested();
            if (section.Items.Count == 0) continue;
            layout.EnsureSpace(70);
            layout.Rule();
            layout.Text(section.Heading, Font.Bold, 14, black, after: 4);
            foreach (var item in section.Items)
            {
                if (item.Label is { Length: > 0 } label) { layout.EnsureSpace(40); layout.Text(label, Font.Bold, 10.5, accent, after: 2); }
                if (item.Text is { Length: > 0 } text) layout.Text(text, Font.Regular, 10.5, black, after: 3);
                if (item.Code is { Length: > 0 } code) layout.Code(code, black);
            }
            layout.Space(6);
        }
        layout.Finish(muted);
        pdf.Save(destination, title, null);
    }

    private static string EnsurePeriod(string s) => s.EndsWith('.') || s.EndsWith('…') ? s : s + ".";

    private static readonly Encoding StrictWinAnsi;

    /// <summary>True when some text of the guide cannot be written with the standard fonts.</summary>
    internal static bool NeedsUnicode(RecordingSession session)
    {
        bool Fits(string? s)
        {
            if (string.IsNullOrEmpty(s)) return true;
            try { StrictWinAnsi.GetBytes(s); return true; }
            catch (EncoderFallbackException) { return false; }
        }
        if (!Fits(session.DisplayTitle) || !Fits(session.Author) || !Fits(session.Summary)) return true;
        foreach (var s in session.Steps)
        {
            if (!Fits(StepText.Heading(s)) || !Fits(s.Description) || !Fits(s.Comment)) return true;
            if (StepDetails.For(s, session.StartedAt).Any(d => !Fits(d.Value))) return true;
        }
        return StepDetails.ForRecording(session).Any(d => !Fits(d.Value));
    }

    internal enum Font { Regular, Bold, Italic, Code }

    // ---------------------------------------------------------------------------------------------- text metrics

    /// <summary>Glyph widths (1/1000 em) of the standard Helvetica fonts for WinAnsi codes 32–126; others use averages.</summary>
    private static readonly short[] HelveticaWidths =
    {
        278,278,355,556,556,889,667,191,333,333,389,584,278,333,278,278,556,556,556,556,556,556,556,556,556,556,278,278,584,584,584,556,
        1015,667,667,722,722,667,611,778,722,278,500,667,556,833,722,778,667,778,722,667,611,722,667,944,667,667,611,278,278,278,469,556,
        333,556,556,500,556,556,278,556,556,222,222,500,222,833,556,556,556,556,333,500,278,556,500,722,500,500,500,334,260,334,584,
    };

    private static readonly short[] HelveticaBoldWidths =
    {
        278,333,474,556,556,889,722,238,333,333,389,584,278,333,278,278,556,556,556,556,556,556,556,556,556,556,333,333,584,584,584,611,
        975,722,722,722,722,667,611,778,722,278,556,722,611,833,722,778,667,778,722,667,611,722,667,944,667,667,611,333,278,333,584,556,
        333,556,611,556,611,556,333,611,611,278,278,556,278,889,611,611,611,611,389,556,333,611,556,778,556,556,500,389,280,389,584,
    };

    internal static double Measure(string text, Font font, double size)
    {
        var bytes = WinAnsi.GetBytes(text);
        if (font == Font.Code) return bytes.Length * 600 * size / 1000.0;   // every letter of the fixed-width font is 600 wide
        double units = 0;
        var table = font == Font.Bold ? HelveticaBoldWidths : HelveticaWidths;
        foreach (var b in bytes)
        {
            units += b switch
            {
                >= 32 and <= 126 => table[b - 32],
                0x91 or 0x92 => font == Font.Bold ? 278 : 222,
                0x93 or 0x94 => font == Font.Bold ? 500 : 333,
                0x85 or 0x97 or 0x89 => 1000,
                0x95 or 0xB7 => 350,
                0xA0 => 278,
                _ => 611,
            };
        }
        return units * size / 1000.0;
    }

    /// <summary>Word wrap by measured width; keeps explicit line breaks; splits words longer than a line.</summary>
    internal static List<string> Wrap(string text, Font font, double size, double width) => Wrap(text, font, size, width, Measure);

    internal static List<string> Wrap(string text, Font font, double size, double width, Func<string, Font, double, double> Measure)
    {
        var result = new List<string>();
        foreach (var paragraph in text.Replace("\r\n", "\n").Split('\n'))
        {
            var current = "";
            foreach (var word in paragraph.Split(' '))
            {
                var candidate = current.Length == 0 ? word : current + " " + word;
                if (Measure(candidate, font, size) <= width)
                {
                    current = candidate;
                    continue;
                }
                if (current.Length > 0) result.Add(current);
                current = word;
                while (current.Length > 1 && Measure(current, font, size) > width)
                {
                    // The longest start that fits, found by halving: trying one letter shorter each time took
                    // minutes on a very long word (a pasted address or code).
                    int lo = 1, hi = current.Length - 1;
                    while (lo < hi)
                    {
                        int mid = (lo + hi + 1) / 2;
                        if (Measure(current[..mid], font, size) <= width) lo = mid; else hi = mid - 1;
                    }
                    result.Add(current[..lo]);
                    current = current[lo..];
                }
            }
            result.Add(current);
        }
        return result;
    }

    internal static string PdfString(string text)
    {
        var sb = new StringBuilder(text.Length + 8).Append('(');
        foreach (var b in WinAnsi.GetBytes(text))
        {
            char c = (char)b;
            if (c is '(' or ')' or '\\') sb.Append('\\').Append(c);
            else if (b < 32 || b > 126) sb.Append('\\').Append(Convert.ToString(b, 8).PadLeft(3, '0'));
            else sb.Append(c);
        }
        return sb.Append(')').ToString();
    }

    private static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    // ---------------------------------------------------------------------------------------------- layout

    private sealed class Layout
    {
        private readonly PdfBuilder _pdf;
        private readonly UnicodeText? _unicode;
        private StringBuilder _content = null!;
        private readonly List<StringBuilder> _pages = new();
        private readonly List<List<int>> _pageImages = new();
        private double _y; // distance from the top edge

        public Layout(PdfBuilder pdf, UnicodeText? unicode)
        {
            _pdf = pdf;
            _unicode = unicode;
            NewPage();
        }

        private double Measure(string text, Font font, double size) =>
            _unicode?.Measure(text, (int)font, size) ?? PdfDocumentWriter.Measure(text, font, size);

        private List<string> Wrap(string text, Font font, double size, double width) =>
            PdfDocumentWriter.Wrap(text, font, size, width, Measure);

        /// <summary>The text operators for a string: standard fonts, or embedded glyphs.</summary>
        private string Show(string text, Font font, double size) =>
            _unicode?.Show(text, (int)font, size) ?? $"/F{(int)font + 1} {N(size)} Tf {PdfString(text)} Tj";

        private static double Width => PageWidth - 2 * Margin;
        private static double Bottom => PageHeight - Margin - 14;

        private void NewPage()
        {
            _content = new StringBuilder();
            _pages.Add(_content);
            _pageImages.Add(new List<int>());
            _y = Margin;
        }

        public void EnsureSpace(double height)
        {
            if (_y + height > Bottom && _y > Margin) NewPage();
        }

        public void Space(double points) => _y += points;

        public void Rule()
        {
            double y = PageHeight - _y;
            _content.Append($"q 0.882 0.894 0.910 RG 0.75 w {N(Margin)} {N(y)} m {N(Margin + Width)} {N(y)} l S Q\n");
            _y += 8;
        }

        public void Text(string text, Font font, double size, (double R, double G, double B) color, double after = 0, double indent = 0)
        {
            double lineHeight = size * 1.3;
            foreach (var line in Wrap(text, font, size, Width - indent))
            {
                EnsureSpace(lineHeight);
                DrawText(line, font, size, color, Margin + indent, _y + size);
                _y += lineHeight;
            }
            _y += after;
        }

        private void DrawText(string text, Font font, double size, (double R, double G, double B) c, double x, double baselineFromTop)
        {
            if (text.Length == 0) return;
            _content.Append($"BT {N(c.R)} {N(c.G)} {N(c.B)} rg {N(x)} {N(PageHeight - baselineFromTop)} Td {Show(text, font, size)} ET\n");
        }

        /// <summary>Code on a light band, a line at a time in the fixed-width font; a line too long for the page carries on under it.</summary>
        public void Code(string code, (double R, double G, double B) color)
        {
            const double size = 9;
            double lineHeight = size * 1.45, pad = 6;
            var lines = code.Replace("\r\n", "\n").Replace("\t", "    ").TrimEnd('\n').Split('\n')
                .SelectMany(l => l.Length == 0 ? new List<string> { "" } : PdfDocumentWriter.Wrap(l, Font.Code, size, Width - 2 * pad - 4, Measure)).ToList();
            EnsureSpace(Math.Min(lines.Count, 4) * lineHeight + 2 * pad);
            void Band(double from, double height) =>
                _content.Append($"q 0.957 0.961 0.969 rg {N(Margin)} {N(PageHeight - from - height)} {N(Width)} {N(height)} re f Q\n");
            Band(_y, pad);
            _y += pad;
            foreach (var line in lines)
            {
                if (_y + lineHeight + pad > Bottom) { Band(_y, pad); NewPage(); Band(_y, pad); _y += pad; }
                Band(_y, lineHeight);
                DrawText(line, Font.Code, size, color, Margin + pad + 2, _y + size + 1.5);
                _y += lineHeight;
            }
            Band(_y, pad);
            _y += pad + 8;
        }

        public void Note(string text, (double R, double G, double B) bar)
        {
            const double size = 10.5;
            var lines = Wrap(text, Font.Regular, size, Width - 18);
            double lineHeight = size * 1.3;
            double height = lines.Count * lineHeight + 10;
            EnsureSpace(Math.Min(height, Bottom - Margin));
            double top = _y, h = Math.Min(height, Bottom - top);
            _content.Append($"q 0.949 0.961 0.976 rg {N(Margin)} {N(PageHeight - top - h)} {N(Width)} {N(h)} re f ")
                    .Append($"{N(bar.R)} {N(bar.G)} {N(bar.B)} rg {N(Margin)} {N(PageHeight - top - h)} 3 {N(h)} re f Q\n");
            _y += 5;
            Text(text, Font.Regular, size, (0.1, 0.1, 0.1), after: 0, indent: 12);
            _y += 9;
        }

        /// <summary>A small logo above the title: at most 48 points high and a third of the page wide.</summary>
        public void Logo(RgbImage image)
        {
            double w = image.Width * 0.75, h = image.Height * 0.75;
            double scale = Math.Min(1.0, Math.Min(Width / 3 / w, 48 / h));
            w *= scale;
            h *= scale;
            int id = _pdf.AddImage(image);
            _pageImages[^1].Add(id);
            _content.Append($"q {N(w)} 0 0 {N(h)} {N(Margin)} {N(PageHeight - _y - h)} cm /Im{id} Do Q\n");
            _y += h + 10;
        }

        public void Image(RgbImage image)
        {
            double w = image.Width * 0.75, h = image.Height * 0.75; // 96 dpi pixels to points
            double scale = Math.Min(1.0, Math.Min(Width / w, (Bottom - Margin) / h));
            w *= scale;
            h *= scale;
            EnsureSpace(h + 6);
            _y += 3;
            int id = _pdf.AddImage(image);
            _pageImages[^1].Add(id);
            double bottom = PageHeight - _y - h;
            _content.Append($"q {N(w)} 0 0 {N(h)} {N(Margin)} {N(bottom)} cm /Im{id} Do Q\n")
                    .Append($"q 0.784 0.804 0.824 RG 0.75 w {N(Margin)} {N(bottom)} {N(w)} {N(h)} re S Q\n");
            _y += h + 6;
        }

        public void Details(IReadOnlyList<(string Label, string Value)> details, (double, double, double) muted, (double, double, double) black)
        {
            const double size = 8.5;
            double lineHeight = size * 1.35;
            EnsureSpace(lineHeight * 2);
            Text("Additional details", Font.Bold, size, muted, after: 1);
            double labelWidth = details.Max(d => Measure(d.Label, Font.Regular, size)) + 12;
            foreach (var (label, value) in details)
            {
                var lines = Wrap(value, Font.Regular, size, Width - labelWidth);
                EnsureSpace(lineHeight * Math.Min(lines.Count, 3));
                DrawText(label, Font.Regular, size, muted, Margin, _y + size);
                foreach (var l in lines)
                {
                    EnsureSpace(lineHeight);
                    DrawText(l, Font.Regular, size, black, Margin + labelWidth, _y + size);
                    _y += lineHeight;
                }
            }
        }

        public void Finish((double, double, double) muted)
        {
            for (int i = 0; i < _pages.Count; i++)
            {
                var label = $"Page {i + 1} of {_pages.Count}";
                double x = PageWidth - Margin - Measure(label, Font.Regular, 8.5);
                _pages[i].Append($"BT {N(muted.Item1)} {N(muted.Item2)} {N(muted.Item3)} rg {N(x)} {N(Margin - 20)} Td {Show(label, Font.Regular, 8.5)} ET\n");
                _pdf.AddPage(_pages[i].ToString(), _pageImages[i]);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------- PNG decoding

    /// <summary>An 8-bit RGB image (alpha dropped onto white), decoded from a non-interlaced 8-bit PNG.</summary>
    internal sealed class RgbImage
    {
        public int Width { get; init; }
        public int Height { get; init; }
        public byte[] Rgb { get; init; } = Array.Empty<byte>();
        /// <summary>A JPEG file embedded as it is (the PDF reader decodes it); null for decoded PNG pixels in <see cref="Rgb"/>.</summary>
        public byte[]? Jpeg { get; init; }
        public int Components { get; init; } = 3;
        /// <summary>
        /// The packed pixel data of an 8-bit RGB PNG, embedded as it is with the PNG row filters declared (PDF
        /// readers undo them); null when the pixels were decoded into <see cref="Rgb"/>.
        /// </summary>
        public byte[]? PngData { get; init; }

        /// <summary>
        /// A JPEG or an 8-bit RGB PNG (the app's screenshots) kept packed as it is, any other PNG decoded; told
        /// apart by the first bytes. Unpacking each screenshot and packing it again made PDFs slow to save.
        /// </summary>
        public static RgbImage FromFile(byte[] data)
        {
            if (!ExportImages.IsJpeg(data)) return Packed(data) ?? FromPng(data);
            var (width, height, components) = ExportImages.JpegFrame(data);
            return new RgbImage { Width = width, Height = height, Jpeg = data, Components = components };
        }

        /// <summary>
        /// An 8-bit, non-interlaced RGB PNG kept packed, after a check that its data unpacks to exactly its rows,
        /// each with a known filter (unpacking is quick; packing again is what was slow). Null for any other PNG.
        /// </summary>
        internal static RgbImage? Packed(byte[] png)
        {
            var (width, height, bitDepth, colorType, interlace, idat) = Chunks(png);
            using (idat)
            {
                if (bitDepth != 8 || interlace != 0 || colorType != 2 || width <= 0 || height <= 0) return null;
                long rowBytes = (long)width * 3 + 1, expected = rowBytes * height, at = 0;
                idat.Position = 0;
                var buffer = new byte[1 << 16];
                using (var z = new ZLibStream(idat, CompressionMode.Decompress, leaveOpen: true))
                {
                    int n;
                    while ((n = z.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        // The first byte of every row names its filter: 0 to 4.
                        for (long row = (at + rowBytes - 1) / rowBytes * rowBytes; row < at + n; row += rowBytes)
                            if (row < expected && buffer[row - at] > 4) throw new InvalidDataException("Unknown PNG filter.");
                        at += n;
                        if (at > expected) throw new InvalidDataException("The PNG image holds more data than its size.");
                    }
                }
                if (at != expected) throw new InvalidDataException("Truncated PNG image data.");
                return new RgbImage { Width = width, Height = height, PngData = idat.ToArray() };
            }
        }

        private static (int Width, int Height, int BitDepth, int ColorType, int Interlace, MemoryStream Idat) Chunks(byte[] png)
        {
            ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
            if (png.Length < 33 || !png.AsSpan(0, 8).SequenceEqual(signature)) throw new InvalidDataException("Not a PNG image.");
            int width = 0, height = 0, colorType = -1, bitDepth = 0, interlace = 0;
            var idat = new MemoryStream();
            int pos = 8;
            while (pos + 12 <= png.Length)
            {
                int length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(pos));
                var type = Encoding.ASCII.GetString(png, pos + 4, 4);
                if (length < 0 || pos + 12 + length > png.Length) throw new InvalidDataException("Truncated PNG.");
                var data = png.AsSpan(pos + 8, length);
                if (type == "IHDR")
                {
                    width = (int)BinaryPrimitives.ReadUInt32BigEndian(data);
                    height = (int)BinaryPrimitives.ReadUInt32BigEndian(data[4..]);
                    bitDepth = data[8];
                    colorType = data[9];
                    interlace = data[12];
                }
                else if (type == "IDAT") idat.Write(data);
                else if (type == "IEND") break;
                pos += 12 + length;
            }
            return (width, height, bitDepth, colorType, interlace, idat);
        }

        public static RgbImage FromPng(byte[] png)
        {
            var (width, height, bitDepth, colorType, interlace, idat) = Chunks(png);
            using var _ = idat;
            if (bitDepth != 8 || interlace != 0 || colorType is not (2 or 6) || width <= 0 || height <= 0)
                throw new NotSupportedException("Only 8-bit, non-interlaced RGB or RGBA PNG images are supported.");
            int channels = colorType == 6 ? 4 : 3, stride = width * channels;

            var raw = new byte[(long)(stride + 1) * height];
            idat.Position = 0;
            using (var z = new ZLibStream(idat, CompressionMode.Decompress))
            {
                int read = 0;
                while (read < raw.Length)
                {
                    int n = z.Read(raw, read, raw.Length - read);
                    if (n == 0) throw new InvalidDataException("Truncated PNG image data.");
                    read += n;
                }
            }

            var rgb = new byte[(long)width * height * 3];
            var prev = new byte[stride];
            var cur = new byte[stride];
            for (int y = 0; y < height; y++)
            {
                int filter = raw[y * (stride + 1)];
                Buffer.BlockCopy(raw, y * (stride + 1) + 1, cur, 0, stride);
                for (int i = 0; i < stride; i++)
                {
                    int left = i >= channels ? cur[i - channels] : 0, up = prev[i], upLeft = i >= channels ? prev[i - channels] : 0;
                    cur[i] = (byte)(cur[i] + filter switch
                    {
                        0 => 0,
                        1 => left,
                        2 => up,
                        3 => (left + up) / 2,
                        4 => Paeth(left, up, upLeft),
                        _ => throw new InvalidDataException("Unknown PNG filter."),
                    });
                }
                for (int x = 0; x < width; x++)
                {
                    int s = x * channels, d = (y * width + x) * 3;
                    if (channels == 4)
                    {
                        int alpha = cur[s + 3];
                        for (int c = 0; c < 3; c++) rgb[d + c] = (byte)((cur[s + c] * alpha + 255 * (255 - alpha)) / 255);
                    }
                    else
                    {
                        rgb[d] = cur[s]; rgb[d + 1] = cur[s + 1]; rgb[d + 2] = cur[s + 2];
                    }
                }
                (prev, cur) = (cur, prev);
            }
            return new RgbImage { Width = width, Height = height, Rgb = rgb };
        }

        private static int Paeth(int a, int b, int c)
        {
            int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
            return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
        }
    }

    // ---------------------------------------------------------------------------------------------- file structure

    private sealed class PdfBuilder
    {
        private readonly List<byte[]> _objects = new();          // 1-based object numbers
        private readonly List<int> _pageObjects = new();
        private readonly Dictionary<int, int> _imageObjects = new(); // image id → object number
        private const int Catalog = 1, Pages = 2, FontRegular = 3, FontBold = 4, FontItalic = 5, FontCode = 6;
        private readonly UnicodeText? _unicode;
        private readonly List<(string Content, IReadOnlyList<int> Images)> _pending = new();

        public PdfBuilder(UnicodeText? unicode)
        {
            _unicode = unicode;
            for (int i = 0; i < 6; i++) _objects.Add(Array.Empty<byte>()); // reserved, filled in Save
        }

        private int Add(byte[] obj)
        {
            _objects.Add(obj);
            return _objects.Count;
        }

        public int AddImage(RgbImage image)
        {
            if (image.Jpeg is { } jpeg)
            {
                var space = image.Components switch { 1 => "/DeviceGray", 4 => "/DeviceCMYK", _ => "/DeviceRGB" };
                var jpegHeader = Encoding.ASCII.GetBytes(
                    $"<< /Type /XObject /Subtype /Image /Width {image.Width} /Height {image.Height} /ColorSpace {space} " +
                    $"/BitsPerComponent 8 /Filter /DCTDecode /Length {jpeg.Length} >>\nstream\n");
                int jpegNumber = Add(Concat(jpegHeader, jpeg, Encoding.ASCII.GetBytes("\nendstream")));
                int jpegId = _imageObjects.Count + 1;
                _imageObjects[jpegId] = jpegNumber;
                return jpegId;
            }
            byte[] compressed;
            string decode = "";
            if (image.PngData is { } packed)
            {
                compressed = packed;
                decode = $" /DecodeParms << /Predictor 15 /Colors 3 /BitsPerComponent 8 /Columns {image.Width} >>";
            }
            else
            {
                using var ms = new MemoryStream();
                using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(image.Rgb);
                compressed = ms.ToArray();
            }
            var header = Encoding.ASCII.GetBytes(
                $"<< /Type /XObject /Subtype /Image /Width {image.Width} /Height {image.Height} /ColorSpace /DeviceRGB " +
                $"/BitsPerComponent 8 /Filter /FlateDecode{decode} /Length {compressed.Length} >>\nstream\n");
            int number = Add(Concat(header, compressed, Encoding.ASCII.GetBytes("\nendstream")));
            int id = _imageObjects.Count + 1;
            _imageObjects[id] = number;
            return id;
        }

        /// <summary>Pages are written in Save, once the embedded fonts (if any) have their object numbers.</summary>
        public void AddPage(string content, IReadOnlyList<int> images) => _pending.Add((content, images));

        private void WritePage(string content, IReadOnlyList<int> images, string extraFonts)
        {
            byte[] compressed;
            using (var ms = new MemoryStream())
            {
                using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(Encoding.ASCII.GetBytes(content));
                compressed = ms.ToArray();
            }
            int contents = Add(Concat(Encoding.ASCII.GetBytes($"<< /Length {compressed.Length} /Filter /FlateDecode >>\nstream\n"),
                compressed, Encoding.ASCII.GetBytes("\nendstream")));
            var xobjects = images.Count == 0 ? "" : " /XObject << " + string.Join(" ", images.Select(i => $"/Im{i} {_imageObjects[i]} 0 R")) + " >>";
            int page = Add(Encoding.ASCII.GetBytes(
                $"<< /Type /Page /Parent {Pages} 0 R /MediaBox [0 0 {N(PageWidth)} {N(PageHeight)}] " +
                $"/Resources << /Font << /F1 {FontRegular} 0 R /F2 {FontBold} 0 R /F3 {FontItalic} 0 R /F4 {FontCode} 0 R{extraFonts} >>{xobjects} >> /Contents {contents} 0 R >>"));
            _pageObjects.Add(page);
        }

        public void Save(Stream destination, string title, string? author)
        {
            var extraFonts = new StringBuilder();
            if (_unicode is not null)
            {
                int index = 0;
                foreach (var (face, (resource, used)) in _unicode.Embedded)
                {
                    var objs = UnicodeText.Objects(face, used, _objects.Count + 1, index++);
                    foreach (var o in objs) Add(o);
                    extraFonts.Append(' ').Append('/').Append(resource).Append(' ').Append(_objects.Count).Append(" 0 R");
                }
            }
            foreach (var (content, images) in _pending) WritePage(content, images, extraFonts.ToString());
            static byte[] Font(string name) => Encoding.ASCII.GetBytes(
                $"<< /Type /Font /Subtype /Type1 /BaseFont /{name} /Encoding /WinAnsiEncoding >>");
            _objects[Catalog - 1] = Encoding.ASCII.GetBytes($"<< /Type /Catalog /Pages {Pages} 0 R >>");
            _objects[Pages - 1] = Encoding.ASCII.GetBytes(
                $"<< /Type /Pages /Kids [{string.Join(" ", _pageObjects.Select(p => p + " 0 R"))}] /Count {_pageObjects.Count} >>");
            _objects[FontRegular - 1] = Font("Helvetica");
            _objects[FontBold - 1] = Font("Helvetica-Bold");
            _objects[FontItalic - 1] = Font("Helvetica-Oblique");
            _objects[FontCode - 1] = Font("Courier");
            int info = Add(Encoding.ASCII.GetBytes(
                $"<< /Title {Utf16(title)} /Creator {Utf16("ClickTrail")}{(author is { Length: > 0 } ? " /Author " + Utf16(author) : "")} >>"));

            var offsets = new long[_objects.Count];
            var header = new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x37, 0x0A, 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A }; // %PDF-1.7 + binary marker
            long pos = 0;
            void W(byte[] b) { destination.Write(b); pos += b.Length; }
            W(header);
            for (int i = 0; i < _objects.Count; i++)
            {
                offsets[i] = pos;
                W(Encoding.ASCII.GetBytes($"{i + 1} 0 obj\n"));
                W(_objects[i]);
                W(Encoding.ASCII.GetBytes("\nendobj\n"));
            }
            long xref = pos;
            var sb = new StringBuilder($"xref\n0 {_objects.Count + 1}\n0000000000 65535 f \n");
            foreach (var o in offsets) sb.Append(o.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
            sb.Append($"trailer\n<< /Size {_objects.Count + 1} /Root {Catalog} 0 R /Info {info} 0 R >>\nstartxref\n{xref}\n%%EOF\n");
            W(Encoding.ASCII.GetBytes(sb.ToString()));
        }

        /// <summary>A PDF text string in UTF-16BE (metadata may contain any language).</summary>
        private static string Utf16(string s) => "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(s)) + ">";

        private static byte[] Concat(params byte[][] parts)
        {
            var result = new byte[parts.Sum(p => p.Length)];
            int at = 0;
            foreach (var p in parts) { Buffer.BlockCopy(p, 0, result, at, p.Length); at += p.Length; }
            return result;
        }
    }
}
