using System.Globalization;
using System.Text;

namespace ClickTrail.Export;

/// <summary>One slide for a class: its picture (PNG or JPEG), its name, the words said over it, and when it is in the video (when that is known).</summary>
public sealed record SlidePage(byte[] Picture, string Title, string Words, double? At);

/// <summary>A card to print and cut out: the term, how to say it, what it means, and where it was explained.</summary>
public sealed record FlashCard(string Term, string? Say, string Meaning, string? From);

/// <summary>A page to print when a course is finished: its name, what it covered, and how long it took.</summary>
public sealed record FinishPage(string Course, IReadOnlyList<string> Topics, double Seconds, string Accent);

/// <summary>Pages laid out freely: slides, cards to cut out, and the page that marks the end of a course.</summary>
public static partial class PdfDocumentWriter
{
    private static readonly (double R, double G, double B) Ink = (0.1, 0.12, 0.15), Muted = (0.36, 0.39, 0.43), Pale = (0.8, 0.83, 0.87);

    /// <summary>The fonts of this computer for text the standard fonts cannot write; null when they can write all of it.</summary>
    private static UnicodeText? UnicodeFor(IPdfFontProvider? fonts, IEnumerable<string?> texts)
    {
        if (fonts is null || texts.All(Fits)) return null;
        var engine = new UnicodeText(fonts);
        return engine.Usable ? engine : null;

        static bool Fits(string? s)
        {
            if (string.IsNullOrEmpty(s)) return true;
            try { StrictWinAnsi.GetBytes(s); return true; }
            catch (EncoderFallbackException) { return false; }
        }
    }

    /// <summary>A page of any size: everything is placed from its top left corner, in points (1/72 inch).</summary>
    private sealed class FreePage(PdfBuilder pdf, UnicodeText? unicode, double width, double height)
    {
        private readonly StringBuilder _content = new();
        private readonly List<int> _images = new();
        public double Width => width;
        public double Height => height;

        private static string Rgb((double R, double G, double B) c) => $"{N(c.R)} {N(c.G)} {N(c.B)}";

        public double Measured(string text, Font font, double size) => unicode?.Measure(text, (int)font, size) ?? Measure(text, font, size);

        public List<string> Lines(string text, Font font, double size, double room) => Wrap(text, font, size, room, Measured);

        public void Fill(double x, double y, double w, double h, (double, double, double) colour) =>
            _content.Append($"q {Rgb(colour)} rg {N(x)} {N(height - y - h)} {N(w)} {N(h)} re f Q\n");

        public void Frame(double x, double y, double w, double h, (double, double, double) colour, double thick) =>
            _content.Append($"q {Rgb(colour)} RG {N(thick)} w {N(x)} {N(height - y - h)} {N(w)} {N(h)} re S Q\n");

        public void Line(double x1, double y1, double x2, double y2, (double, double, double) colour, double thick, bool dashed = false) =>
            _content.Append($"q {Rgb(colour)} RG {N(thick)} w {(dashed ? "[3 3] 0 d " : "")}{N(x1)} {N(height - y1)} m {N(x2)} {N(height - y2)} l S Q\n");

        /// <summary>One line of text with its baseline <paramref name="y"/> from the top.</summary>
        public void Line(string text, Font font, double size, (double, double, double) colour, double x, double y)
        {
            if (text.Length > 0) _content.Append(Block(unicode, text, font, size, colour, x, height - y));
        }

        /// <summary>Words wrapped into a width, from the top <paramref name="y"/>; returns where they end.</summary>
        public double Words(string text, Font font, double size, (double, double, double) colour, double x, double y, double room, bool centred = false, int most = int.MaxValue)
        {
            var lines = Lines(text, font, size, room);
            if (lines.Count > most) { lines = lines.Take(most).ToList(); lines[^1] = lines[^1].TrimEnd(' ', '.', ',') + "…"; }
            // Words that begin in a script from right to left stand at the other side.
            bool right = !centred && unicode?.FromRight(text) == true;
            foreach (var line in lines)
            {
                Line(line, font, size, colour, centred ? x + (room - Measured(line, font, size)) / 2 : right ? x + room - Measured(line, font, size) : x, y + size);
                y += size * 1.3;
            }
            return y;
        }

        public void Picture(RgbImage image, double x, double y, double w, double h)
        {
            int id = pdf.AddImage(image);
            _images.Add(id);
            _content.Append($"q {N(w)} 0 0 {N(h)} {N(x)} {N(height - y - h)} cm /Im{id} Do Q\n");
        }

        public void Done() => pdf.AddPage(_content.ToString(), _images, width, height);
    }

    /// <summary>
    /// Slides: each picture fills a page of its own shape. With <paramref name="notes"/>, A4 pages with the picture at the
    /// top and the words under it, for the one who teaches.
    /// </summary>
    public static void WriteSlides(Stream destination, string title, IReadOnlyList<SlidePage> slides, bool notes, IPdfFontProvider? fonts = null, CancellationToken ct = default)
    {
        var unicode = notes ? UnicodeFor(fonts, slides.SelectMany(s => new[] { s.Title, s.Words }).Append(title)) : null;
        var pdf = new PdfBuilder(unicode);
        for (int n = 0; n < slides.Count; n++)
        {
            ct.ThrowIfCancellationRequested();
            var slide = slides[n];
            var image = RgbImage.FromFile(slide.Picture);
            double shape = image.Width / (double)image.Height;
            if (!notes)
            {
                // The longer side is 960 points, as on slides (13.3 inches).
                var full = new FreePage(pdf, null, shape >= 1 ? 960 : 960 * shape, shape >= 1 ? 960 / shape : 960);
                full.Picture(image, 0, 0, full.Width, full.Height);
                full.Done();
                continue;
            }
            const double margin = 48;
            double room = PageWidth - 2 * margin, w = shape >= 1 ? room : 380 * shape, h = w / shape;
            var page = new FreePage(pdf, unicode, PageWidth, PageHeight);
            page.Picture(image, margin + (room - w) / 2, margin, w, h);
            page.Frame(margin + (room - w) / 2, margin, w, h, Pale, 0.75);
            double y = margin + h + 22;
            if (slide.Title.Length > 0) y = page.Words(slide.Title, Font.Bold, 14, Ink, margin, y, room) + 4;
            if (slide.At is { } at) y = page.Words($"In the video at {Core.Video.PublishSheet.Clock(at)}", Font.Regular, 9, Muted, margin, y, room) + 8;
            foreach (var line in slide.Words.Length > 0 ? page.Lines(slide.Words, Font.Regular, 11.5, room) : new List<string>())
            {
                if (y + 16 > PageHeight - margin - 14)
                {
                    Foot(page, n);
                    page = new FreePage(pdf, unicode, PageWidth, PageHeight);
                    y = margin;
                }
                page.Line(line, Font.Regular, 11.5, Ink, margin, y + 11.5);
                y += 11.5 * 1.45;
            }
            Foot(page, n);
        }
        pdf.Save(destination, title, null);

        void Foot(FreePage page, int n)
        {
            string label = $"{title}: slide {n + 1} of {slides.Count}";
            page.Line(page.Lines(label, Font.Regular, 8.5, PageWidth - 96)[0], Font.Regular, 8.5, Muted, 48, PageHeight - 28);
            page.Done();
        }
    }

    /// <summary>Cards on a page: two across and four down.</summary>
    private const int CardsAcross = 2, CardsDown = 4;

    /// <summary>
    /// Cards to print on both sides and cut out: the terms on one page, what they mean on the next, each behind its own
    /// term when the sheet is turned over its long edge.
    /// </summary>
    public static void WriteFlashCards(Stream destination, string title, IReadOnlyList<FlashCard> cards, IPdfFontProvider? fonts = null, CancellationToken ct = default)
    {
        var unicode = UnicodeFor(fonts, cards.SelectMany(c => new[] { c.Term, c.Say, c.Meaning, c.From }).Append(title));
        var pdf = new PdfBuilder(unicode);
        const double margin = 30;
        double w = (PageWidth - 2 * margin) / CardsAcross, h = (PageHeight - 2 * margin) / CardsDown;
        for (int from = 0; from < cards.Count; from += CardsAcross * CardsDown)
        {
            ct.ThrowIfCancellationRequested();
            var set = cards.Skip(from).Take(CardsAcross * CardsDown).ToList();
            var front = new FreePage(pdf, unicode, PageWidth, PageHeight);
            var back = new FreePage(pdf, unicode, PageWidth, PageHeight);
            front.Words($"{title}: print on both sides, turned over the long edge, then cut along the lines.", Font.Regular, 8, Muted, margin, 10, PageWidth - 2 * margin, most: 1);
            for (int k = 0; k < set.Count; k++)
            {
                double x = margin + k % CardsAcross * w, y = margin + k / CardsAcross * h, pad = 16;
                Middle(front, set[k].Term, Font.Bold, 21, Ink, x + pad, y, w - 2 * pad, h, set[k].Say is { Length: > 0 } say ? "Say: " + say : null);
                if (set[k].From is { Length: > 0 } where) front.Words(where, Font.Regular, 8, Muted, x + pad, y + h - 22, w - 2 * pad, centred: true, most: 1);
                // The back is seen turned over, so its columns run the other way.
                double bx = margin + (CardsAcross - 1 - k % CardsAcross) * w;
                Middle(back, set[k].Meaning, Font.Regular, 14, Ink, bx + pad, y, w - 2 * pad, h, null);
            }
            for (int i = 0; i <= CardsAcross; i++) front.Line(margin + i * w, margin, margin + i * w, PageHeight - margin, Pale, 0.6, dashed: true);
            for (int i = 0; i <= CardsDown; i++) front.Line(margin, margin + i * h, PageWidth - margin, margin + i * h, Pale, 0.6, dashed: true);
            front.Done();
            back.Done();
        }
        pdf.Save(destination, title, null);

        static void Middle(FreePage page, string text, Font font, double size, (double, double, double) colour, double x, double y, double w, double h, string? under)
        {
            // Long words and long meanings are set smaller until they fit the card.
            var lines = page.Lines(text, font, size, w);
            while (size > 9 && (lines.Count * size * 1.3 > h - 60 || text.Split(' ').Any(word => page.Measured(word, font, size) > w))) lines = page.Lines(text, font, size -= 1, w);
            double tall = lines.Count * size * 1.3 + (under is null ? 0 : 18), at = y + (h - tall) / 2;
            at = page.Words(text, font, size, colour, x, at, w, centred: true);
            if (under is not null) page.Words(under, Font.Italic, 10.5, Muted, x, at + 4, w, centred: true, most: 1);
        }
    }

    /// <summary>A page (A4, on its side) for the one who finished the course: its name, a line for theirs and the date, and what it covered.</summary>
    public static void WriteFinishPage(Stream destination, FinishPage finish, IPdfFontProvider? fonts = null)
    {
        var unicode = UnicodeFor(fonts, finish.Topics.Append(finish.Course));
        var pdf = new PdfBuilder(unicode);
        double w = PageHeight, h = PageWidth;
        var page = new FreePage(pdf, unicode, w, h);
        var rgb = Core.Video.Colour.Parse(finish.Accent) is { } a ? (a.R / 255.0, a.G / 255.0, a.B / 255.0) : (0.11, 0.31, 0.85);
        page.Frame(26, 26, w - 52, h - 52, rgb, 2.2);
        page.Frame(32, 32, w - 64, h - 64, Pale, 0.7);
        const double x = 84;
        double room = w - 2 * x;
        double y = page.Words("Course finished", Font.Regular, 15, Muted, x, 66, room, centred: true) + 6;
        y = page.Words(finish.Course, Font.Bold, page.Lines(finish.Course, Font.Bold, 32, room).Count > 2 ? 22 : 32, Ink, x, y, room, centred: true, most: 3) + 4;
        page.Fill(w / 2 - 36, y + 4, 72, 3, rgb);
        y += 26;
        // Hours matter to whoever is shown the page.
        int minutes = (int)Math.Round(finish.Seconds / 60);
        string length = minutes >= 60 ? $"{minutes / 60} h {minutes % 60} min" : $"{Math.Max(1, minutes)} min";
        y = page.Words($"{finish.Topics.Count} {(finish.Topics.Count == 1 ? "video" : "videos")}, {length} of lessons", Font.Regular, 12, Muted, x, y, room, centred: true) + 16;
        // What it covered, in as many columns as it needs, down each column in turn.
        double bottom = h - 128, size = finish.Topics.Count > 36 ? 8.5 : finish.Topics.Count > 18 ? 9.5 : finish.Topics.Count > 8 ? 11 : 14, line = size * 1.6;
        int rows = Math.Max(1, (int)((bottom - y) / line)), columns = Math.Clamp((int)Math.Ceiling(finish.Topics.Count / (double)rows), 1, 4);
        if (finish.Topics.Count > 8) columns = Math.Max(2, columns);
        rows = Math.Min(rows, (int)Math.Ceiling(finish.Topics.Count / (double)columns));
        double column = room / columns, left = x;
        // A few topics stand in the middle of the page, and a short list in the middle of its height.
        if (columns == 1) left = x + Math.Max(0, (room - finish.Topics.Select((t, i) => page.Measured($"{i + 1}. {t}", Font.Regular, size)).DefaultIfEmpty(0).Max() - 6) / 2);
        y += Math.Max(0, Math.Min(40, (bottom - y - rows * line) / 3));
        for (int i = 0; i < finish.Topics.Count; i++)
        {
            int c = i / rows, r = i % rows;
            if (c >= columns) break;
            bool last = c == columns - 1 && r == rows - 1 && i < finish.Topics.Count - 1;
            string text = last ? $"and {finish.Topics.Count - i} more" : $"{i + 1}. {finish.Topics[i]}";
            var fitted = page.Lines(text, Font.Regular, size, column - 18);
            page.Line(fitted.Count > 1 ? fitted[0].TrimEnd() + "…" : fitted[0], Font.Regular, size, Ink, left + c * column + 6, y + r * line + size);
        }
        page.Line(x, h - 84, x + room * 0.55, h - 84, Muted, 0.8);
        page.Line("Name", Font.Regular, 9.5, Muted, x, h - 68);
        page.Line(x + room * 0.68, h - 84, x + room, h - 84, Muted, 0.8);
        page.Line("Date", Font.Regular, 9.5, Muted, x + room * 0.68, h - 68);
        page.Done();
        pdf.Save(destination, finish.Course, null);
    }
}
