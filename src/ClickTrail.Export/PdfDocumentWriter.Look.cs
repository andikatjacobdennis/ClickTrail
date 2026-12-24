using System.Globalization;
using System.Text;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Text;
using ClickTrail.Core.Video;

namespace ClickTrail.Export;

/// <summary>A place on a page that leads to a place on another one; everything is counted from the top left corner, in points.</summary>
public sealed record PageLink(int From, double X, double Y, double W, double H, int To, double ToY);

/// <summary>What the templates change in a guide's PDF: a cover, a list of the steps with page numbers, steps beside their picture, boxes to tick.</summary>
public static partial class PdfDocumentWriter
{
    private static (double R, double G, double B) Rgb(string hex) => Colour.Parse(hex) is var (_, r, g, b) ? (r / 255.0, g / 255.0, b / 255.0) : (0, 0, 0);

    /// <summary>What one step shows, before it is put on a page. The picture's size is in points.</summary>
    internal sealed record StepSheet(int Number, string Title, bool IsNote, IReadOnlyList<(string Text, Font Font, bool Note)> Said, string? Picture, double W, double H,
        string? Under, IReadOnlyList<(string Label, string Value)> Details);

    private sealed record StepInks((double R, double G, double B) Heading, (double R, double G, double B) Bar, (double R, double G, double B) Muted, (double R, double G, double B) Black);

    private static string Damaged(GuideWords words) => words["The screenshot for this step could not be included (the image file is damaged)."];

    private static StepSheet SheetOf(RecordedStep s, DocumentLook look, RecordingSession session, IReadOnlyDictionary<int, string> screenshots, IReadOnlyDictionary<int, string>? missingNotes, GuideWords words)
    {
        string title = words.With("Step {0} — {1}", s.Number, StepText.Heading(s));
        if (s.IsNote) return new StepSheet(s.Number, title, true, new[] { (s.Description, Font.Regular, true) }, null, 0, 0, null, Array.Empty<(string, string)>());

        var said = new List<(string Text, Font Font, bool Note)>();
        if (s.Action != ActionKind.Comment) said.Add((Scripts.Sentence(s.Description), Font.Regular, false));
        if (s.Kept is { IsBlock: true } kept)
        {
            said.Add((words[kept.Title], Font.Bold, false));
            said.Add((kept.Text, Font.Code, false));
        }
        if (s.Comment is { Length: > 0 } comment) said.Add((comment, Font.Regular, true));
        double w = 0, h = 0;
        string? picture = null;
        if (screenshots.TryGetValue(s.Number, out var file))
        {
            try
            {
                var size = ExportImages.Size(Head(file));
                (picture, w, h) = (file, size.Width * 0.75, size.Height * 0.75);   // 96 pixels to the inch
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                said.Add((Damaged(words), Font.Italic, false));
            }
            if (picture is not null && (w <= 0 || h <= 0)) { picture = null; said.Add((Damaged(words), Font.Italic, false)); }
        }
        else
        {
            said.Add((words["No screenshot is available for this step."] + " "
                + (missingNotes is not null && missingNotes.TryGetValue(s.Number, out var n) ? n : StepText.ScreenshotUnavailableReason(s, words)), Font.Italic, false));
        }
        return new StepSheet(s.Number, title, false, said, picture, w, h, picture is not null && s.RedactedAreas > 0 ? words["Parts of this screenshot were redacted."] : null,
            look.Details ? StepDetails.For(s, session.StartedAt, words) : Array.Empty<(string, string)>());
    }

    /// <summary>The first bytes of a picture, which tell its size: a PNG says it at once, a JPEG somewhere before its pixels.</summary>
    private static byte[] Head(string file)
    {
        using var stream = File.OpenRead(file);
        var start = new byte[32];
        int read = stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
        if (!ExportImages.IsJpeg(start.AsSpan(0, read))) return start[..read];
        return File.ReadAllBytes(file);
    }

    private sealed partial class Layout
    {
        private bool _cover;
        private readonly Dictionary<int, (int Page, double Y)> _marks = new();
        private readonly List<(int Step, int Page, double Y, double H, double WordsEnd)> _contents = new();

        /// <summary>A broad line in the brand's colour, with the title well below the top of the page.</summary>
        public void StartCover((double R, double G, double B) colour)
        {
            _cover = true;
            _content.Append($"q {N(colour.R)} {N(colour.G)} {N(colour.B)} rg {N(Margin)} {N(PageHeight - 178)} {N(Width)} 7 re f Q\n");
            _y = 206;
        }

        public void EndCover() => NewPage();
        public void TurnPage() => NewPage();

        /// <summary>Remembers where a step begins, for the list of steps and the reader's bookmarks.</summary>
        public void Mark(int step, string title)
        {
            _marks[step] = (_pages.Count - 1, _y);
            _pdf.Bookmark(title, _pages.Count - 1, Math.Max(0, _y - 6));
        }

        /// <summary>A line of the list of steps; its page number is written when every page is there.</summary>
        public void ContentsLine(int step, string text, (double, double, double) ink, (double, double, double) muted)
        {
            const double size = 10.5, lineHeight = size * 1.55, numbers = 26;
            var lines = Wrap(text, Font.Regular, size, Width - numbers - 40);
            EnsureSpace(lines.Count * lineHeight);
            double top = _y;
            DrawText(step.ToString(CultureInfo.InvariantCulture), Font.Regular, size, muted, Margin, _y + size);
            foreach (var line in lines)
            {
                DrawText(line, Font.Regular, size, ink, Margin + numbers, _y + size);
                _y += lineHeight;
            }
            _contents.Add((step, _pages.Count - 1, top, lines.Count * lineHeight, Margin + numbers + Measure(lines[^1], Font.Regular, size)));   // counted from the side where the page begins
        }

        /// <summary>The page numbers of the list of steps, with a dotted line to each, and its links.</summary>
        private List<PageLink> FinishContents((double R, double G, double B) muted)
        {
            const double size = 10.5;
            var links = new List<PageLink>();
            foreach (var (step, page, y, h, wordsEnd) in _contents)
            {
                if (!_marks.TryGetValue(step, out var at)) continue;
                var number = (at.Page + 1).ToString(CultureInfo.InvariantCulture);
                double wide = Measure(number, Font.Regular, size), x = PageWidth - Margin - wide, baseline = PageHeight - (y + h - size * 0.55), from = wordsEnd + 8, to = x - 8;
                _pages[page].Append(Block(_unicode, number, Font.Regular, size, muted, Side(x, wide), baseline));
                if (to - from > 12) _pages[page].Append($"q 0.72 0.74 0.77 RG 0.8 w 1 J [0.1 4] 0 d {N(Side(from, to - from))} {N(baseline + 1)} m {N(Side(from, to - from) + to - from)} {N(baseline + 1)} l S Q\n");
                links.Add(new PageLink(page, Margin, y, Width, h, at.Page, Math.Max(0, at.Y - 6)));
            }
            return links;
        }

        /// <summary>A header or footer: what stands on the left, in the middle and on the right.</summary>
        private void PageLine(StringBuilder page, string line, double baseline, int index, DocumentLook look, RecordingSession session, (double R, double G, double B) muted)
        {
            const double size = 8.5;
            var (left, middle, right) = DocumentLook.Sides(line);
            Put(left, _ => Margin);
            Put(middle, w => (PageWidth - w) / 2);
            Put(right, w => PageWidth - Margin - w);

            void Put(string part, Func<double, double> where)
            {
                if (part.Length == 0) return;
                var text = DocumentLook.Fill(part, session.DisplayTitle, session.Author, session.StartedAt, index + 1, _pages.Count);
                // A long title is cut, so that it never runs into the page number.
                double room = middle.Length > 0 ? Width / 3 - 8 : right.Length > 0 && left.Length > 0 ? Width * 0.72 : Width;
                var fitted = Wrap(text, Font.Regular, size, room);
                if (fitted.Count > 1) text = fitted[0].TrimEnd() + "…";
                if (text.Length > 0) page.Append(Block(_unicode, text, Font.Regular, size, muted, where(Measure(text, Font.Regular, size)), baseline));
            }
        }

        /// <summary>How a step is laid out at one size of its picture.</summary>
        private readonly record struct Shape(bool Beside, double Indent, double Words, double W, double H, double Text, double Tall);

        private const double Box = 11, Gap = 18, Smallest = 0.8;

        private Shape ShapeOf(StepSheet s, DocumentLayout kind, double scale)
        {
            double page = Bottom - Margin, indent = kind == DocumentLayout.Checklist && !s.IsNote ? Box + 9 : 0;
            bool beside = kind == DocumentLayout.Side && s.Picture is not null;
            double title = 12 + Wrap(s.Title, Font.Bold, 13, Width - indent).Count * 13 * 1.3;
            double Said(double words) => s.Said.Sum(p => p.Font == Font.Code ? CodeTall(p.Text, words - indent, SmallestCode)
                : p.Note ? Wrap(p.Text, Font.Regular, 10.5, words - indent - 18).Count * 10.5 * 1.3 + 14
                : Wrap(p.Text, p.Font, SizeOf(p.Font), words - indent).Count * SizeOf(p.Font) * 1.3 + 4);
            double words = beside ? Width * 0.36 : Width, text = Said(words);
            // Words longer than a page cannot stand beside a picture; they go over it instead.
            if (beside && text > page - title - 20) (beside, words, text) = (false, Width, Said(Width));
            double under = s.Under is null ? 0 : Wrap(s.Under, Font.Italic, 10, words - indent).Count * 13 + 2;
            double details = 0;
            if (s.Details.Count > 0)
            {
                double labels = LabelsOf(s.Details);
                details = 8.5 * 1.3 + 1 + s.Details.Sum(d => Wrap(d.Value, Font.Regular, 8.5, Width - labels).Count) * 8.5 * 1.35;
            }
            double w = 0, h = 0;
            if (s.Picture is not null)
            {
                (w, h) = beside ? Fitted(s.W, s.H, (Width - words - Gap) * scale, page * 0.75 * scale)
                    : kind == DocumentLayout.Checklist ? Fitted(s.W, s.H, (Width - indent) * 0.62 * scale, 190 * scale)
                    // A tall picture is made as small as its page needs, so that its heading and words stand over it.
                    : Fitted(s.W, s.H, Width * scale, Math.Max(page * 0.45, page - title - text - under - details - 18) * scale);
            }
            double tall = title + (beside ? Math.Max(text, h + 6) : text + (h > 0 ? h + 9 : 0)) + under + details + 8;
            return new Shape(beside, indent, words, w, h, text, tall);
        }

        private static double SizeOf(Font font) => font switch { Font.Italic => 10, Font.Bold => 9.5, _ => 10.5 };

        /// <summary>The smallest letters for what a terminal showed: a row of 132 fits on the page.</summary>
        private const double SmallestCode = 6;

        private double LabelsOf(IReadOnlyList<(string Label, string Value)> details) => details.Max(d => Measure(d.Label, Font.Regular, 8.5)) + 12;

        /// <summary>
        /// The steps that go on the page next, from <paramref name="from"/> on, and the size of their pictures: up to a
        /// fifth smaller where one step more fits on the page that way. Starts a new page when not even one step fits.
        /// </summary>
        public (int Last, double Scale) Fit(IReadOnlyList<StepSheet> steps, int from, DocumentLayout kind)
        {
            double Tall(int step, double scale) => ShapeOf(steps[step], kind, scale).Tall;
            double sum = Tall(from, Smallest), room = Bottom - _y + 8;   // the space after the last step may be cut off
            if (sum > room && _y > Margin) { NewPage(); room = Bottom - _y + 8; }
            double low = Smallest;
            int last = from;
            if (sum > room)
            {
                low = 0.3;
                if (Tall(from, low) > room) return (from, 1);   // words longer than a page: they flow over as many as they need
            }
            else
            {
                while (last + 1 < steps.Count && sum + Tall(last + 1, Smallest) <= room) sum += Tall(++last, Smallest);
            }
            bool All(double scale) => Enumerable.Range(from, last - from + 1).Sum(k => Tall(k, scale)) <= room;
            double high = 1;
            if (All(high)) return (last, high);
            for (int k = 0; k < 10; k++)
            {
                double middle = (low + high) / 2;
                if (All(middle)) low = middle; else high = middle;
            }
            return (last, low);
        }

        /// <summary>One step: its words with the picture under or beside them, or a small one with a box to tick before the heading.</summary>
        /// <param name="instead">What is said when the picture turned out to be damaged.</param>
        public void Step(StepSheet s, RgbImage? image, string? instead, DocumentLayout kind, bool frame, double scale, StepInks inks, string detailsHeading)
        {
            var shape = ShapeOf(s, kind, scale);
            EnsureSpace(Math.Min(shape.Tall - 8, Bottom - Margin));

            Mark(s.Number, s.Title);
            Rule();
            if (shape.Indent > 0) _content.Append($"q {N(inks.Muted.R)} {N(inks.Muted.G)} {N(inks.Muted.B)} RG 1 w {N(Side(Margin, Box))} {N(PageHeight - _y - 13)} {N(Box)} {N(Box)} re S Q\n");
            Text(s.Title, Font.Bold, 13, inks.Heading, after: 4, indent: shape.Indent);
            double top = _y;
            foreach (var (part, font, note) in instead is null ? s.Said : s.Said.Append((instead, Font.Italic, false)))
            {
                if (font == Font.Code) Code(part, inks.Black, shape.Indent, shape.Words, SmallestCode);
                else if (note) Note(part, inks.Bar, shape.Indent, shape.Words);
                else Text(part, font, SizeOf(font), font is Font.Italic or Font.Bold ? inks.Muted : inks.Black, after: 4, indent: shape.Indent, room: shape.Words);
            }
            if (image is not null && shape.Beside)
            {
                Place(image, Margin + shape.Words + Gap, top + 2, shape.W, shape.H, frame);
                _y = Math.Max(_y, top + shape.H + 6);
            }
            else if (image is not null)
            {
                EnsureSpace(shape.H + 6);
                _y += 3;
                Place(image, Margin + shape.Indent, _y, shape.W, shape.H, frame);
                _y += shape.H + 6;
            }
            if (image is not null && s.Under is not null) Text(s.Under, Font.Italic, 10, inks.Muted, after: 2, indent: shape.Indent, room: shape.Words);
            if (s.Details.Count > 0) Details(s.Details, inks.Muted, inks.Black, detailsHeading);
            Space(8);
        }
    }

    // ---------------------------------------------------------------------------------------------- the serif fonts

    /// <summary>Widths (1/1000 em) of the standard serif fonts for WinAnsi codes 32 to 126; the others use averages.</summary>
    private static readonly short[] SerifWidths =
    {
        250,333,408,500,500,833,778,180,333,333,500,564,250,333,250,278,500,500,500,500,500,500,500,500,500,500,278,278,564,564,564,444,
        921,722,667,667,722,611,556,722,722,333,389,722,611,889,722,722,556,722,667,556,611,722,722,944,722,722,611,333,278,333,469,500,
        333,444,500,444,500,444,333,500,500,278,278,500,278,778,500,500,500,500,333,389,278,500,500,722,500,500,444,480,200,480,541,
    };

    private static readonly short[] SerifBoldWidths =
    {
        250,333,555,500,500,1000,833,278,333,333,500,570,250,333,250,278,500,500,500,500,500,500,500,500,500,500,333,333,570,570,570,500,
        930,722,667,722,722,667,611,778,778,389,500,778,667,944,722,778,611,778,722,556,667,722,722,1000,722,722,667,333,278,333,581,500,
        333,500,556,444,556,444,333,500,556,278,333,556,278,833,556,500,556,556,444,389,333,556,500,722,500,500,444,394,220,394,520,
    };

    private static readonly short[] SerifItalicWidths =
    {
        250,333,420,500,500,833,778,214,333,333,500,675,250,333,250,278,500,500,500,500,500,500,500,500,500,500,333,333,675,675,675,500,
        920,611,611,667,722,611,611,722,722,333,444,667,556,833,667,722,611,722,611,500,556,722,611,833,611,556,556,389,278,389,422,500,
        333,500,500,444,500,444,278,500,500,278,278,444,278,722,500,500,500,500,389,389,278,500,444,667,444,444,389,400,275,400,541,
    };

    internal static double SerifUnits(byte[] text, Font font)
    {
        var table = font switch { Font.Bold => SerifBoldWidths, Font.Italic => SerifItalicWidths, _ => SerifWidths };
        double units = 0;
        foreach (var b in text)
        {
            units += b switch
            {
                >= 32 and <= 126 => table[b - 32],
                0x91 or 0x92 => 333,
                0x93 or 0x94 => font switch { Font.Bold => 500, Font.Italic => 556, _ => 444 },
                0x96 => 500,
                0x85 or 0x97 or 0x99 => font == Font.Italic ? 889 : 1000,
                0x95 => 350,
                0xB7 or 0xA0 => 250,
                >= 0xC0 and <= 0xDE => 722,
                >= 0xDF => 500,
                _ => 500,
            };
        }
        return units;
    }
}
