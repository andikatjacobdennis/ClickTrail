using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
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
public static partial class PdfDocumentWriter
{
    private const double PageWidth = 595.28, PageHeight = 841.89, Margin = 48;
    private static readonly Encoding WinAnsi;

    static PdfDocumentWriter()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        WinAnsi = Encoding.GetEncoding(1252, new EncoderReplacementFallback("?"), DecoderFallback.ReplacementFallback);
        StrictWinAnsi = Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    /// <param name="look">The template the document is made with; the plain one when not given.</param>
    public static void Write(Stream destination, RecordingSession session, IReadOnlyDictionary<int, string> screenshots,
        IReadOnlyDictionary<int, string>? missingNotes = null, CancellationToken ct = default, IProgress<int>? progress = null,
        IPdfFontProvider? fonts = null, DocumentLook? look = null)
    {
        look ??= DocumentLook.Plain;
        bool serif = look.Letters == DocumentLetters.Serif;
        var words = GuideWords.Of(session);
        UnicodeText? unicode = null;
        if (fonts is not null && (NeedsUnicode(session) || UnicodeFor(fonts, new[] { look.Header, look.Footer }) is not null))
        {
            var engine = new UnicodeText(fonts, serif) { RightToLeft = words.RightToLeft };
            if (engine.Usable) unicode = engine;
        }
        var pdf = new PdfBuilder(unicode) { Language = words.Language, Serif = serif, RightToLeft = words.RightToLeft };
        var layout = new Layout(pdf, unicode) { Serif = serif, RightToLeft = words.RightToLeft };
        var accent = look.AccentOn("#FFFFFF") is { } brand ? Rgb(brand) : (0.0, 0.243, 0.573);
        var bar = look.Accent is { } pure ? Rgb(pure) : accent;
        var muted = (0.36, 0.36, 0.36);
        var black = (0.1, 0.1, 0.1);
        var heading = look.HeadingsOn("#FFFFFF") is { } own ? Rgb(own) : black;
        var steps = session.Steps.OrderBy(s => s.Number).ToList();

        if (look.Cover) layout.StartCover(bar);
        if (screenshots.TryGetValue(0, out var logoPath))
        {
            try { layout.Logo(RgbImage.FromFile(File.ReadAllBytes(logoPath))); }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException) { }
        }
        if (look.Cover) layout.Space(24);
        layout.Text(session.DisplayTitle, Font.Bold, look.Cover ? 32 : 22, accent, after: look.Cover ? 12 : 4);
        if (session.Author is { Length: > 0 } a) layout.Text(words.With("By {0}", a), Font.Regular, look.Cover ? 13 : 10.5, muted, after: look.Cover ? 14 : 6);
        if (session.Summary is { Length: > 0 } summary) layout.Text(summary, Font.Regular, look.Cover ? 11.5 : 10.5, black, after: look.Cover ? 14 : 8);
        var facts = StepDetails.ForRecording(session, words).Select(f => f.Label + ": " + f.Value).Append(words["Steps"] + ": " + session.Steps.Count);
        if (look.Facts) layout.Text(string.Join("     ", facts), Font.Regular, 8.5, muted, after: 14);
        else layout.Space(8);
        if (look.Cover) layout.EndCover();
        if (look.Contents && steps.Count > 1)
        {
            layout.Text(words["Steps"], Font.Bold, 15, accent, after: 8);
            foreach (var s in steps) layout.ContentsLine(s.Number, StepText.Heading(s), black, muted);
            if (look.Cover) layout.TurnPage(); else layout.Space(14);
        }

        // Steps are put on pages whole: a heading never stands on one page and its picture on the next.
        var sheets = steps.Select(s => SheetOf(s, look, session, screenshots, missingNotes, words)).ToList();
        var inks = new StepInks(heading, bar, muted, black);
        int done = 0, last = -1;
        double scale = 1;
        for (int i = 0; i < sheets.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (i > last) (last, scale) = layout.Fit(sheets, i, look.Layout);
            var sheet = sheets[i];
            RgbImage? image = null;
            string? instead = null;
            if (sheet.Picture is not null)
            {
                try { image = RgbImage.FromFile(File.ReadAllBytes(sheet.Picture)); }
                catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    instead = Damaged(words); // a damaged screenshot must not stop the whole document
                }
            }
            layout.Step(sheet, image, instead, look.Layout, look.Frame, scale, inks, words["Additional details"]);
            if (image is not null) progress?.Report(++done);
        }
        layout.Finish(muted, words["Page {0} of {1}"], look, session);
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
        var words = GuideWords.Of(session);
        if (!Fits(session.DisplayTitle) || !Fits(session.Author) || !Fits(session.Summary) || GuideWords.All.Any(t => !Fits(words[t]))) return true;
        foreach (var s in session.Steps)
        {
            if (!Fits(StepText.Heading(s)) || !Fits(s.Description) || !Fits(s.Comment) || !Fits(s.Kept?.Text)) return true;
            if (StepDetails.For(s, session.StartedAt, words).Any(d => !Fits(d.Value))) return true;
        }
        return StepDetails.ForRecording(session, words).Any(d => !Fits(d.Value));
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

    internal static double Measure(string text, Font font, double size) => Measure(text, font, size, serif: false);

    internal static double Measure(string text, Font font, double size, bool serif)
    {
        var bytes = WinAnsi.GetBytes(text);
        if (font == Font.Code) return bytes.Length * 600 * size / 1000.0;   // every letter of the fixed-width font is 600 wide
        if (serif) return SerifUnits(bytes, font) * size / 1000.0;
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
                    lo = Whole(current, lo);
                    if (lo == current.Length) break;
                    result.Add(current[..lo]);
                    current = current[lo..];
                }
            }
            result.Add(current);
        }
        return result;
    }

    /// <summary>A line of text as a page's operators: the standard fonts, or embedded glyphs. It begins at a place counted from the bottom left corner.</summary>
    private static string Block(UnicodeText? unicode, string text, Font font, double size, (double R, double G, double B) colour, double x, double y, bool? fromRight = null)
    {
        string ink = $"{N(colour.R)} {N(colour.G)} {N(colour.B)}";
        string show = unicode?.Show(text, (int)font, size, x, y, fromRight) ?? $"/F{(int)font + 1} {N(size)} Tf {PdfString(text)} Tj";
        // Letters made bolder with a line round them need the colour for that line too.
        string line = unicode is not null && show.Contains(" Tr ", StringComparison.Ordinal) ? ink + " RG " : "";
        return $"BT {ink} rg {line}{N(x)} {N(y)} Td {show} ET\n";
    }

    /// <summary>The last place at or before this one where a letter with its marks ends; at least the first letter.</summary>
    private static int Whole(string text, int at)
    {
        int end = StringInfo.GetNextTextElementLength(text);
        // Only the letters just before the place matter, but a mark can belong to a letter some way back.
        for (int next = end; next <= at && next < text.Length; next += StringInfo.GetNextTextElementLength(text, next)) end = next;
        return at == text.Length ? at : end;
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

    private sealed partial class Layout
    {
        private readonly PdfBuilder _pdf;
        private readonly UnicodeText? _unicode;
        private StringBuilder _content = null!;
        private readonly List<StringBuilder> _pages = new();
        private readonly List<List<int>> _pageImages = new();
        private double _y; // distance from the top edge

        /// <summary>Letters with small lines at their ends (the standard serif fonts) in place of the plain ones.</summary>
        public bool Serif { get; init; }

        /// <summary>The guide's language runs from right to left, and so do its pages: what stands on the left in others stands on the right.</summary>
        public bool RightToLeft { get; init; }

        /// <summary>The left edge of something, which on such pages is as far from the other side.</summary>
        private double Side(double x, double width) => RightToLeft ? PageWidth - x - width : x;

        private bool FromRight(string paragraph) => _unicode?.FromRight(paragraph) == true;

        public Layout(PdfBuilder pdf, UnicodeText? unicode)
        {
            _pdf = pdf;
            _unicode = unicode;
            NewPage();
        }

        private double Measure(string text, Font font, double size) =>
            _unicode?.Measure(text, (int)font, size) ?? PdfDocumentWriter.Measure(text, font, size, Serif);

        private List<string> Wrap(string text, Font font, double size, double width) =>
            PdfDocumentWriter.Wrap(text, font, size, width, Measure);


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

        public void Text(string text, Font font, double size, (double R, double G, double B) color, double after = 0, double indent = 0, double? room = null)
        {
            double lineHeight = size * 1.3, width = (room ?? Width) - indent;
            foreach (var paragraph in text.Replace("\r\n", "\n").Split('\n'))
            {
                bool fromRight = FromRight(paragraph);
                foreach (var line in Wrap(paragraph, font, size, width))
                {
                    EnsureSpace(lineHeight);
                    DrawText(line, font, size, color, Margin + indent, _y + size, width, fromRight);
                    _y += lineHeight;
                }
            }
            _y += after;
        }

        /// <param name="room">
        /// How much room the line has: one that runs from right to left begins at the other end of it, and on a page that does so every line. Without it,
        /// the line begins at <paramref name="x"/>, counted from the side where the page begins.
        /// </param>
        private void DrawText(string text, Font font, double size, (double R, double G, double B) c, double x, double baselineFromTop, double? room = null, bool? fromRight = null)
        {
            if (text.Length == 0) return;
            bool right = fromRight ?? FromRight(text);
            double at = room is { } wide ? Side(x, wide) + (right || RightToLeft ? wide - Measure(text, font, size) : 0) : RightToLeft ? PageWidth - x - Measure(text, font, size) : x;
            _content.Append(Block(_unicode, text, font, size, c, at, PageHeight - baselineFromTop, right));
        }

        private const double CodeSize = 9, CodePad = 6;
        private static double CodeLine(double size) => size * 1.45;

        /// <summary>
        /// The lines of code as they stand in <paramref name="width"/>, with all their spaces: a line that is too long carries on under itself. The
        /// screen of a terminal has a fixed number of letters in a row, so its letters get smaller first, down to <paramref name="smallest"/>.
        /// </summary>
        private (List<string> Lines, double Size) CodeLines(string code, double width, double smallest = CodeSize)
        {
            width -= 2 * CodePad + 4;
            var given = code.Replace("\r\n", "\n").Replace("\t", "    ").TrimEnd('\n').Split('\n').Select(l => l.TrimEnd()).ToList();
            double widest = given.Max(l => Measure(l, Font.Code, CodeSize)), size = widest <= width ? CodeSize : Math.Clamp(Math.Floor(CodeSize * width / widest * 20) / 20, smallest, CodeSize);
            var lines = new List<string>();
            foreach (var line in given)
            {
                var rest = line;
                while (rest.Length > 1 && Measure(rest, Font.Code, size) > width)
                {
                    int lo = 1, hi = rest.Length - 1;
                    while (lo < hi)
                    {
                        int mid = (lo + hi + 1) / 2;
                        if (Measure(rest[..mid], Font.Code, size) <= width) lo = mid; else hi = mid - 1;
                    }
                    lo = Whole(rest, lo);
                    // Between two words, where there is a place for it in the second half.
                    if (lo < rest.Length && rest.LastIndexOf(' ', lo, lo / 2) is > 0 and var space) lo = space + 1;
                    if (lo >= rest.Length) break;
                    lines.Add(rest[..lo].TrimEnd());
                    rest = rest[lo..];
                }
                lines.Add(rest);
            }
            return (lines, size);
        }

        private double CodeTall(string code, double width, double smallest = CodeSize)
        {
            var (lines, size) = CodeLines(code, width, smallest);
            return lines.Count * CodeLine(size) + 2 * CodePad + 8;
        }

        /// <summary>Code on a light band, a line at a time in the fixed-width font.</summary>
        public void Code(string code, (double R, double G, double B) color, double indent = 0, double? room = null, double smallest = CodeSize)
        {
            double width = (room ?? Width) - indent, left = Side(Margin + indent, width);
            var (lines, size) = CodeLines(code, width, smallest);
            double lineHeight = CodeLine(size), pad = CodePad;
            EnsureSpace(Math.Min(lines.Count, 4) * lineHeight + 2 * pad);
            void Band(double from, double height) =>
                _content.Append($"q 0.957 0.961 0.969 rg {N(left)} {N(PageHeight - from - height)} {N(width)} {N(height)} re f Q\n");
            Band(_y, pad);
            _y += pad;
            foreach (var line in lines)
            {
                if (_y + lineHeight + pad > Bottom) { Band(_y, pad); NewPage(); Band(_y, pad); _y += pad; }
                Band(_y, lineHeight);
                // Code runs from left to right everywhere.
                if (line.Length > 0) _content.Append(Block(_unicode, line, Font.Code, size, color, left + pad + 2, PageHeight - _y - size - 1.5, false));
                _y += lineHeight;
            }
            Band(_y, pad);
            _y += pad + 8;
        }

        public void Note(string text, (double R, double G, double B) bar, double indent = 0, double? room = null)
        {
            const double size = 10.5;
            double width = (room ?? Width) - indent, left = Side(Margin + indent, width);
            var lines = text.Replace("\r\n", "\n").Split('\n').SelectMany(p => Wrap(p, Font.Regular, size, width - 18).Select(l => (Text: l, FromRight: FromRight(p)))).ToList();
            // The bar stands where the lines begin.
            bool right = RightToLeft || lines.All(l => l.FromRight);
            double lineHeight = size * 1.3, whole = lines.Count * lineHeight + 10;
            // A note that is longer than a page begins under its heading, and its band goes on over the next pages.
            EnsureSpace(whole <= Bottom - Margin ? whole : 4 * lineHeight + 10);
            for (int at = 0; at < lines.Count;)
            {
                int count = Math.Clamp((int)((Bottom - _y - 10) / lineHeight), 1, lines.Count - at);
                double h = count * lineHeight + 10;
                _content.Append($"q 0.949 0.961 0.976 rg {N(left)} {N(PageHeight - _y - h)} {N(width)} {N(h)} re f ")
                        .Append($"{N(bar.R)} {N(bar.G)} {N(bar.B)} rg {N(right ? left + width - 3 : left)} {N(PageHeight - _y - h)} 3 {N(h)} re f Q\n");
                _y += 5;
                foreach (var (line, fromRight) in lines.GetRange(at, count))
                {
                    DrawText(line, Font.Regular, size, (0.1, 0.1, 0.1), Margin + indent + 12, _y + size, width - 18, fromRight);
                    _y += lineHeight;
                }
                at += count;
                _y += 5;
                if (at < lines.Count) NewPage();
            }
            _y += 4;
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
            _content.Append($"q {N(w)} 0 0 {N(h)} {N(Side(Margin, w))} {N(PageHeight - _y - h)} cm /Im{id} Do Q\n");
            _y += h + 10;
        }

        /// <summary>A picture's size in points, made smaller where it does not fit.</summary>
        private static (double W, double H) Fitted(double w, double h, double widest, double tallest)
        {
            double scale = Math.Min(1.0, Math.Min(widest / w, tallest / h));
            return (w * scale, h * scale);
        }

        private void Place(RgbImage image, double x, double top, double w, double h, bool frame)
        {
            int id = _pdf.AddImage(image);
            _pageImages[^1].Add(id);
            x = Side(x, w);
            double bottom = PageHeight - top - h;
            _content.Append($"q {N(w)} 0 0 {N(h)} {N(x)} {N(bottom)} cm /Im{id} Do Q\n");
            if (frame) _content.Append($"q 0.784 0.804 0.824 RG 0.75 w {N(x)} {N(bottom)} {N(w)} {N(h)} re S Q\n");
        }

        public void Details(IReadOnlyList<(string Label, string Value)> details, (double, double, double) muted, (double, double, double) black, string heading)
        {
            const double size = 8.5;
            double lineHeight = size * 1.35;
            EnsureSpace(lineHeight * 2);
            Text(heading, Font.Bold, size, muted, after: 1);
            double labelWidth = LabelsOf(details);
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

        public void Finish((double, double, double) muted, string page = "Page {0} of {1}", DocumentLook? look = null, RecordingSession? session = null)
        {
            var links = FinishContents(muted);
            for (int i = 0; i < _pages.Count; i++)
            {
                // A cover stands alone: no line at its top or bottom.
                if (i > 0 || !_cover)
                {
                    if (look?.Header is { Length: > 0 } header) PageLine(_pages[i], header, PageHeight - Margin + 16, i, look, session!, muted);
                    if (look?.Footer is { Length: > 0 } footer) PageLine(_pages[i], footer, Margin - 20, i, look, session!, muted);
                    else
                    {
                        var label = page.Replace("{0}", (i + 1).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal).Replace("{1}", _pages.Count.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
                        double wide = Measure(label, Font.Regular, 8.5), x = Side(PageWidth - Margin - wide, wide);
                        _pages[i].Append(Block(_unicode, label, Font.Regular, 8.5, muted, x, Margin - 20));
                    }
                }
                _pdf.AddPage(_pages[i].ToString(), _pageImages[i], links: links.Where(l => l.From == i).ToList());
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
        private readonly List<(string Content, IReadOnlyList<int> Images, double Width, double Height, IReadOnlyList<PageLink> Links)> _pending = new();
        private readonly List<(string Title, int Page, double Y)> _outline = new();

        /// <summary>The document's language ("fr"), told to screen readers; null leaves it out.</summary>
        public string? Language { get; init; }
        public bool Serif { get; init; }
        /// <summary>Two pages side by side begin on the right.</summary>
        public bool RightToLeft { get; init; }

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
        public void AddPage(string content, IReadOnlyList<int> images, double width = PageWidth, double height = PageHeight, IReadOnlyList<PageLink>? links = null) =>
            _pending.Add((content, images, width, height, links ?? Array.Empty<PageLink>()));

        /// <summary>A line in the reader's list of bookmarks, for a place counted from the top of a page.</summary>
        public void Bookmark(string title, int page, double y) => _outline.Add((title, page, y));

        /// <summary>Where a link or a bookmark leads: a page and a height on it.</summary>
        private string Place(int page, double y) => $"[{_pageObjects[page]} 0 R /XYZ null {N(_pending[page].Height - y)} null]";

        /// <summary>The bookmarks, written after the pages; the number of their first object, or null when there are none.</summary>
        private int? WriteOutline()
        {
            if (_outline.Count < 2) return null;
            int root = _objects.Count + 1;
            Add(Encoding.ASCII.GetBytes($"<< /Type /Outlines /First {root + 1} 0 R /Last {root + _outline.Count} 0 R /Count {_outline.Count} >>"));
            for (int i = 0; i < _outline.Count; i++)
            {
                var (title, page, y) = _outline[i];
                Add(Encoding.ASCII.GetBytes($"<< /Title {Utf16(title)} /Parent {root} 0 R{(i > 0 ? $" /Prev {root + i} 0 R" : "")}{(i < _outline.Count - 1 ? $" /Next {root + i + 2} 0 R" : "")} /Dest {Place(page, y)} >>"));
            }
            return root;
        }

        private void WritePage(int index, string extraFonts)
        {
            var (content, images, width, height, links) = _pending[index];
            byte[] compressed;
            using (var ms = new MemoryStream())
            {
                using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(Encoding.ASCII.GetBytes(content));
                compressed = ms.ToArray();
            }
            int contents = Add(Concat(Encoding.ASCII.GetBytes($"<< /Length {compressed.Length} /Filter /FlateDecode >>\nstream\n"),
                compressed, Encoding.ASCII.GetBytes("\nendstream")));
            var xobjects = images.Count == 0 ? "" : " /XObject << " + string.Join(" ", images.Select(i => $"/Im{i} {_imageObjects[i]} 0 R")) + " >>";
            var annotations = links.Select(l => Add(Encoding.ASCII.GetBytes(
                $"<< /Type /Annot /Subtype /Link /Rect [{N(l.X)} {N(height - l.Y - l.H)} {N(l.X + l.W)} {N(height - l.Y)}] /Border [0 0 0] /Dest {Place(l.To, l.ToY)} >>"))).ToList();
            _objects[_pageObjects[index] - 1] = Encoding.ASCII.GetBytes(
                $"<< /Type /Page /Parent {Pages} 0 R /MediaBox [0 0 {N(width)} {N(height)}] " +
                $"/Resources << /Font << /F1 {FontRegular} 0 R /F2 {FontBold} 0 R /F3 {FontItalic} 0 R /F4 {FontCode} 0 R{extraFonts} >>{xobjects} >> /Contents {contents} 0 R"
                + (annotations.Count == 0 ? "" : $" /Annots [{string.Join(" ", annotations.Select(n => n + " 0 R"))}]") + " >>");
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
            // The pages' numbers first: links and bookmarks lead to pages that are written later.
            foreach (var _ in _pending) _pageObjects.Add(Add(Array.Empty<byte>()));
            for (int i = 0; i < _pending.Count; i++) WritePage(i, extraFonts.ToString());
            int? outline = WriteOutline();
            static byte[] Font(string name) => Encoding.ASCII.GetBytes(
                $"<< /Type /Font /Subtype /Type1 /BaseFont /{name} /Encoding /WinAnsiEncoding >>");
            _objects[Catalog - 1] = Encoding.ASCII.GetBytes($"<< /Type /Catalog /Pages {Pages} 0 R{(Language is { } language && language.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? $" /Lang ({language})" : "")}"
                + (outline is { } root ? $" /Outlines {root} 0 R" : "") + $" /ViewerPreferences << /DisplayDocTitle true{(RightToLeft ? " /Direction /R2L" : "")} >> >>");
            _objects[Pages - 1] = Encoding.ASCII.GetBytes(
                $"<< /Type /Pages /Kids [{string.Join(" ", _pageObjects.Select(p => p + " 0 R"))}] /Count {_pageObjects.Count} >>");
            _objects[FontRegular - 1] = Font(Serif ? "Times-Roman" : "Helvetica");
            _objects[FontBold - 1] = Font(Serif ? "Times-Bold" : "Helvetica-Bold");
            _objects[FontItalic - 1] = Font(Serif ? "Times-Italic" : "Helvetica-Oblique");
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
