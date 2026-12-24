using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Templates for saved documents: colours, letters, a cover, the lines of each page, and how steps are laid out.</summary>
public sealed class DocumentLookTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FileRecordingStore _store;
    private readonly RecordingSession _session;
    private readonly RecordingExporter _exporter;

    public DocumentLookTests()
    {
        _store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        _session = new RecordingSession
        {
            Id = Guid.NewGuid(), Title = "Add a supplier", Author = "Purchasing team", Summary = "How to add a new supplier, from the first call to the approved record.",
            StartedAt = SampleSessions.Start, EndedAt = SampleSessions.Start.AddMinutes(4), OperatingSystem = "Windows 10.0.26200",
        };
        _store.Create(_session);
        string[] names = { "Suppliers", "New", "Company name", "Tax number", "Payment terms", "Save", "Send for approval", "Close" };
        for (int i = 0; i < names.Length; i++)
        {
            var step = new RecordedStep
            {
                Number = i + 1, Action = ActionKind.LeftClick, Timestamp = SampleSessions.Start.AddSeconds(10 + i * 20), Elapsed = TimeSpan.FromSeconds(10 + i * 20),
                ApplicationName = "Supplier register", WindowTitle = "Supplier register", TargetName = names[i], TargetControlType = "button",
                Description = $"User left-clicked “{names[i]}” in Supplier register", ScreenshotStatus = ScreenshotStatus.Captured, Pointer = new PixelPoint(300 + i * 40, 200 + i * 20),
            };
            if (i == 2) step.Comment = "Write the name as it stands on the invoice.\nAbbreviations make a supplier hard to find.";
            _session.Steps.Add(step);
            Picture(step, 1280, 720, i);
        }
        _session.Steps.Add(new RecordedStep { Number = 9, Action = ActionKind.Note, Description = "Tip: tell the supplier when to expect the first order.", DescriptionEdited = true, ScreenshotStatus = ScreenshotStatus.NotApplicable, Timestamp = SampleSessions.Start.AddMinutes(3) });
        _session.Steps.Add(new RecordedStep { Number = 10, Action = ActionKind.KeyPress, KeyChord = "Alt+F4", Description = "User pressed Alt+F4", ScreenshotStatus = ScreenshotStatus.Expired, Timestamp = SampleSessions.Start.AddMinutes(3.5) });
        _store.Save(_session);
        _exporter = new RecordingExporter(_store, fonts: new SystemPdfFonts());
    }

    public void Dispose() => _dir.Dispose();

    /// <summary>Something like a window: a title bar, a list, a form with fields, and a button in another place each time.</summary>
    private void Picture(RecordedStep step, int w, int h, int n)
    {
        using var frame = CapturedFrame.Allocate(new PixelRect(0, 0, w, h));
        void Box(int x, int y, int bw, int bh, byte r, byte g, byte b)
        {
            for (int j = Math.Max(0, y); j < Math.Min(h, y + bh); j++)
                for (int i = Math.Max(0, x); i < Math.Min(w, x + bw); i++) { int at = (j * w + i) * 4; (frame.Pixels[at], frame.Pixels[at + 1], frame.Pixels[at + 2], frame.Pixels[at + 3]) = (b, g, r, 255); }
        }
        Box(0, 0, w, h, 246, 247, 249); Box(0, 0, w, 44, 38, 50, 66); Box(0, 44, 260, h - 44, 228, 233, 239);
        for (int i = 0; i < 9; i++) Box(20, 70 + i * 60, 200, 18, i == n ? (byte)30 : (byte)176, i == n ? (byte)100 : (byte)186, 200);
        for (int i = 0; i < 5; i++) { Box(310, 90 + i * 90, 160, 14, 120, 130, 140); Box(310, 112 + i * 90, 620, 36, 255, 255, 255); Box(310, 147 + i * 90, 620, 2, 170, 180, 190); }
        Box(960, 100 + n * 60, 220, 48, 11, 110, 79);
        if (step.ScreenshotFile is not null) File.Delete(_store.ResolveScreenshot(_session.Id, step.ScreenshotFile)!);
        using var s = _store.CreateScreenshot(_session.Id, step.Number, out var rel);
        new WicPngEncoder().EncodePng(frame, s);
        step.ScreenshotFile = rel;
    }

    private async Task<string> Saved(ExportFormat format, DocumentLook look, string name)
    {
        var result = await _exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_dir.Path, name), format, OverwriteConfirmed: true, Look: look));
        if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } keep) { Directory.CreateDirectory(keep); File.Copy(result.OutputPath, Path.Combine(keep, Path.GetFileName(result.OutputPath)), true); }
        return result.OutputPath;
    }

    // ------------------------------------------------------------------ PDF

    private sealed record PdfPage(string Text, IReadOnlyList<int> Pictures, string Raw);

    /// <summary>The pages of a PDF: the words of the standard fonts as written, the pictures placed, and the drawing itself.</summary>
    private static List<PdfPage> Pages(byte[] pdf)
    {
        var raw = Encoding.Latin1.GetString(pdf);
        var objects = Regex.Matches(raw, @"(?<n>\d+) 0 obj\n(?<body>.*?)\nendobj\n", RegexOptions.Singleline).ToDictionary(m => int.Parse(m.Groups["n"].Value), m => m.Groups["body"].Value);
        var kids = Regex.Match(objects[2], @"/Kids \[(.*?)\]").Groups[1].Value;
        return Regex.Matches(kids, @"(\d+) 0 R").Select(k => objects[int.Parse(k.Groups[1].Value)]).Select(page =>
        {
            var body = objects[int.Parse(Regex.Match(page, @"/Contents (\d+) 0 R").Groups[1].Value)];
            int at = body.IndexOf("stream\n", StringComparison.Ordinal) + 7;
            using var z = new ZLibStream(new MemoryStream(Encoding.Latin1.GetBytes(body[at..body.LastIndexOf("\nendstream", StringComparison.Ordinal)])), CompressionMode.Decompress);
            using var r = new StreamReader(z, Encoding.Latin1);
            var drawn = r.ReadToEnd();
            var text = string.Join("\n", Regex.Matches(drawn, @"\((?<t>(?:\\.|[^\\)])*)\) Tj").Select(m => Regex.Replace(m.Groups["t"].Value, @"\\(\d{3}|.)", e =>
                e.Groups[1].Length == 3 ? Encoding.GetEncoding(1252).GetString(new[] { Convert.ToByte(e.Groups[1].Value, 8) }) : e.Groups[1].Value)));
            return new PdfPage(text, Regex.Matches(drawn, @"/Im(\d+) Do").Select(m => int.Parse(m.Groups[1].Value)).ToList(), drawn);
        }).ToList();
    }

    [Fact]
    public async Task A_work_instruction_has_a_cover_a_list_with_the_right_page_numbers_and_lines_on_each_page()
    {
        var look = DocumentLook.BuiltIn.Single(l => l.Name == "Work instruction");
        var bytes = await File.ReadAllBytesAsync(await Saved(ExportFormat.Pdf, look, "Work.pdf"));
        var pages = Pages(bytes);

        // The cover stands alone.
        Assert.Contains("Add a supplier", pages[0].Text);
        Assert.Contains("By Purchasing team", pages[0].Text);
        Assert.DoesNotContain("1 / ", pages[0].Text);
        Assert.DoesNotContain("Step 1", pages[0].Text);

        // Each line of the list gives the page its step is on.
        var list = pages[1].Text.Split('\n');
        for (int n = 1; n <= 10; n++)
        {
            int at = pages.FindIndex(2, p => p.Text.Contains($"Step {n} — ", StringComparison.Ordinal));
            Assert.True(at >= 2, $"step {n} is missing");
            Assert.Contains((at + 1).ToString(), list);
        }
        Assert.Contains($"2 / {pages.Count}", pages[1].Text);
        Assert.All(pages.Skip(1).Select((p, i) => (p, i)), x => { Assert.Contains($"{x.i + 2} / {pages.Count}", x.p.Text); Assert.Contains("Purchasing team", x.p.Text); Assert.Contains("2026-01-15", x.p.Text); });
        Assert.DoesNotContain("Additional details", string.Join("\n", pages.Select(p => p.Text)));

        var raw = Encoding.Latin1.GetString(bytes);
        Assert.Equal(10, Regex.Matches(raw, "/Subtype /Link").Count);
        Assert.Contains("/Outlines", raw);
        Assert.Equal(8, Regex.Matches(raw, @"/Subtype /Image").Count);
        AssertExact(raw);
    }

    [Theory]
    [InlineData("Handout", 3)]
    [InlineData("Checklist", 3)]
    [InlineData("Plain", 5)]
    public async Task A_step_is_never_split_from_its_picture(string name, int most)
    {
        var look = DocumentLook.BuiltIn.Single(l => l.Name == name);
        var pages = Pages(await File.ReadAllBytesAsync(await Saved(ExportFormat.Pdf, look, name + ".pdf")));
        Assert.All(pages, p => Assert.Equal(p.Pictures.Count, Enumerable.Range(1, 8).Count(n => p.Text.Contains($"Step {n} — ", StringComparison.Ordinal))));
        Assert.All(pages, p => Assert.Equal(Regex.Matches(p.Text, "Additional details").Count, look.Details ? Regex.Matches(p.Text, "Pointer|Keys").Count : 0));
        Assert.True(pages.Count <= most, $"{pages.Count} pages");
        Assert.Contains("Write the name as it stands on the invoice.", string.Join("\n", pages.Select(p => p.Text)).Replace("\n", " "));
        Assert.Contains("No screenshot is available", string.Join("\n", pages.Select(p => p.Text)).Replace("\n", " "));
        // Boxes to tick stand before the steps that are done, not before a note.
        if (name == "Checklist") Assert.Equal(9, pages.Sum(p => Regex.Matches(p.Raw, @"11 11 re S").Count));
    }

    [Fact]
    public async Task Tall_small_damaged_and_wordy_steps_all_find_their_place()
    {
        Picture(_session.Steps[0], 700, 1900, 0);                                    // a tall window: as large as leaves room for its heading
        Picture(_session.Steps[1], 240, 120, 1);                                     // a small one stays at its own size
        _session.Steps[3].Comment = string.Join("\n", Enumerable.Repeat("A line that says a little about the tax number and where it stands on the invoice.", 90));
        File.WriteAllBytes(_store.ResolveScreenshot(_session.Id, _session.Steps[4].ScreenshotFile)!, File.ReadAllBytes(_store.ResolveScreenshot(_session.Id, _session.Steps[4].ScreenshotFile)!)[..200]);
        File.WriteAllText(_store.ResolveScreenshot(_session.Id, _session.Steps[5].ScreenshotFile)!, "not a picture");
        foreach (var look in DocumentLook.BuiltIn)
        {
            var bytes = await File.ReadAllBytesAsync(await Saved(ExportFormat.Pdf, look, "Places " + look.Name + ".pdf"));
            var pages = Pages(bytes);
            AssertExact(Encoding.Latin1.GetString(bytes));
            bool tallSeen = false;
            foreach (var p in pages)
                foreach (Match m in Regex.Matches(p.Raw, @"q (?<w>[\d.]+) 0 0 (?<h>[\d.]+) (?<x>[\d.]+) (?<y>[\d.]+) cm /Im"))
                {
                    double At(string name) => double.Parse(m.Groups[name].Value, System.Globalization.CultureInfo.InvariantCulture);
                    Assert.True(At("x") >= 40 && At("x") + At("w") <= 556 && At("y") >= 50 && At("y") + At("h") <= 802, $"{look.Name}: {m.Value}");
                    if (Math.Abs(At("w") / At("h") - 2) < 0.01) Assert.InRange(At("w"), 179.9, 180.1);
                    if (Math.Abs(At("w") / At("h") - 700.0 / 1900) < 0.01) { tallSeen = true; Assert.Contains("Step 1 — ", p.Text); }
                }
            Assert.True(tallSeen, look.Name);
            Assert.Equal(6, pages.Sum(p => p.Pictures.Count));
            Assert.Equal(2, Regex.Matches(string.Join(" ", pages.Select(p => p.Text)).Replace("\n", " "), "could not be included").Count);
            Assert.Equal(90, Regex.Matches(string.Join(" ", pages.Select(p => p.Text)).Replace("\n", " "), "A line that says").Count);
            // Every page with those lines has the note's band behind them, and the heading is not left alone.
            Assert.All(pages.Where(p => p.Text.Contains("A line that says", StringComparison.Ordinal)), p => Assert.Contains("0.949 0.961 0.976 rg", p.Raw));
            Assert.Contains("A line that says", pages.Single(p => p.Text.Contains("Step 4 — ", StringComparison.Ordinal)).Text);
        }
    }

    private static void AssertExact(string raw)
    {
        int start = raw.LastIndexOf("startxref\n", StringComparison.Ordinal);
        var lines = raw[int.Parse(raw[(start + 10)..raw.IndexOf('\n', start + 10)])..].Split('\n');
        int count = int.Parse(lines[1].Split(' ')[1]);
        for (int i = 1; i < count; i++) Assert.StartsWith($"{i} 0 obj\n", raw[int.Parse(lines[2 + i][..10])..]);
    }

    [Fact]
    public void Serif_letters_are_measured_as_wide_as_they_are()
    {
        // The system's own face with the same widths as the standard one, letter by letter.
        foreach (var (file, font) in new[] { ("times.ttf", PdfDocumentWriter.Font.Regular), ("timesbd.ttf", PdfDocumentWriter.Font.Bold), ("timesi.ttf", PdfDocumentWriter.Font.Italic) })
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), file);
            if (!File.Exists(path)) continue;
            var face = new System.Windows.Media.GlyphTypeface(new Uri(path));
            for (int c = 32; c <= 126; c++)
                Assert.True(Math.Abs(face.AdvanceWidths[face.CharacterToGlyphMap[c]] * 1000 - PdfDocumentWriter.SerifUnits(new[] { (byte)c }, font)) < 1.5, $"{file} '{(char)c}'");
        }
    }

    [Fact]
    public async Task Serif_letters_and_other_scripts_go_together()
    {
        _session.Steps[0].Comment = "Поставщик: नया";
        var raw = Encoding.Latin1.GetString(await File.ReadAllBytesAsync(await Saved(ExportFormat.Pdf, DocumentLook.BuiltIn.Single(l => l.Name == "Report"), "Report.pdf")));
        Assert.Contains("/BaseFont /Times-Roman", raw);
        Assert.Contains("TimesNewRoman", raw);
        AssertExact(raw);
    }

    // ------------------------------------------------------------------ DOCX

    /// <summary>The order a word processor expects inside these elements; one that is out of order can make it refuse a file.</summary>
    internal static readonly Dictionary<string, string[]> Orders = new()
    {
        ["pPr"] = new[] { "pStyle", "keepNext", "keepLines", "pageBreakBefore", "widowControl", "numPr", "pBdr", "shd", "tabs", "bidi", "spacing", "ind", "contextualSpacing", "jc", "outlineLvl", "rPr" },
        ["rPr"] = new[] { "rStyle", "rFonts", "b", "bCs", "i", "iCs", "noProof", "color", "sz", "szCs", "u", "rtl", "lang" },
        ["tblPr"] = new[] { "tblStyle", "bidiVisual", "tblW", "jc", "tblInd", "tblBorders", "tblLayout", "tblCellMar" },
        ["sectPr"] = new[] { "headerReference", "footerReference", "type", "pgSz", "pgMar", "cols", "titlePg" },
        ["tcPr"] = new[] { "tcW", "gridSpan", "vAlign" },
    };

    [Fact]
    public async Task Every_template_makes_a_document_that_a_word_processor_can_read()
    {
        foreach (var look in DocumentLook.BuiltIn.Append(new DocumentLook { Name = "Own", Accent = "#B5179E", Headings = "#3A0CA3", Letters = DocumentLetters.Serif, Header = "{title} | {date} | {page}", Frame = false }))
        {
            using var zip = ZipFile.OpenRead(await Saved(ExportFormat.Docx, look, look.Name + ".docx"));
            string Read(string name) { using var r = new StreamReader(zip.GetEntry(name)!.Open()); return r.ReadToEnd(); }
            var parts = zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.Ordinal) || e.FullName.EndsWith(".rels", StringComparison.Ordinal)).ToDictionary(e => e.FullName, e => XDocument.Parse(Read(e.FullName)));
            foreach (var (part, xml) in parts)
                foreach (var e in xml.Descendants().Where(e => Orders.ContainsKey(e.Name.LocalName)))
                {
                    var order = Orders[e.Name.LocalName];
                    var places = e.Elements().Select(c => Array.IndexOf(order, c.Name.LocalName)).ToList();
                    Assert.True(places.All(p => p >= 0) && places.SequenceEqual(places.Order()), $"{look.Name}, {part}: {e}");
                }

            // Whatever is referred to is there, and its type is told.
            var types = Read("[Content_Types].xml");
            foreach (var target in parts["word/_rels/document.xml.rels"].Root!.Elements().Select(r => r.Attribute("Target")!.Value)) Assert.NotNull(zip.GetEntry("word/" + target));
            Assert.Equal(look.Header is not null, zip.GetEntry("word/header1.xml") is not null);
            Assert.Equal(look.Header is not null, types.Contains("header1.xml", StringComparison.Ordinal));
            var doc = Read("word/document.xml");
            Assert.Equal(look.Cover, doc.Contains("<w:titlePg/>", StringComparison.Ordinal));
            Assert.Equal(look.Contents ? 10 : 0, Regex.Matches(doc, "<w:hyperlink ").Count);
            Assert.Equal(10, Regex.Matches(doc, "<w:bookmarkStart ").Count);
            Assert.Equal(look.Layout == DocumentLayout.Checklist ? 9 : 0, Regex.Matches(doc, "<w14:checkbox>").Count);
            Assert.Equal(look.Details, doc.Contains("Additional details", StringComparison.Ordinal));
            Assert.All(parts["word/document.xml"].Descendants().Where(e => e.Name.LocalName == "tc"), c => Assert.Equal("p", c.Elements().Last().Name.LocalName));

            var foot = string.Concat(parts["word/footer1.xml"].Descendants().Where(e => e.Name.LocalName is "t" or "fldSimple").Select(e => e.Name.LocalName == "t" ? e.Value : ""));
            Assert.Contains(look.Footer is null ? "Page 1 of 1" : "1 / 1", foot);
            var styles = Read("word/styles.xml");
            if (look.Name == "Own") { Assert.Contains("B5179E", styles); Assert.Contains("3A0CA3", styles); Assert.Contains("Georgia", styles); Assert.DoesNotContain("003E92", styles); Assert.DoesNotContain("C8CDD2", doc); }
        }
    }

    // ------------------------------------------------------------------ web pages

    [Fact]
    public async Task A_web_page_takes_the_colours_and_lines_of_a_template()
    {
        _session.Title = "A \"title\" </style><script>alert(1)</script> \\ & more";
        var look = new DocumentLook { Name = "Own", Accent = "#FFE600", Cover = true, Layout = DocumentLayout.Checklist, Details = false, Facts = false, Header = "{title}", Footer = "{author} | {page} / {pages}" };
        var html = await File.ReadAllTextAsync(await Saved(ExportFormat.Html, look, "Own.html"));
        Assert.DoesNotContain("<script", html);
        Assert.Single(Regex.Matches(html, "</style>"));
        Assert.Contains("content:counter(page) \" / \" counter(pages)", html);
        Assert.Contains("@bottom-left{content:\"Purchasing team\"", html);
        Assert.Contains("@page :first{@top-left{content:none}", html);
        Assert.Contains("<header class=\"cover\">", html);
        Assert.Equal(9, Regex.Matches(html, "type=\"checkbox\"").Count);
        Assert.DoesNotContain("<details", html);
        Assert.DoesNotContain("class=\"facts\"", html);
        // Yellow words cannot be read on white, so they get a darker shade; on dark paper the yellow stays.
        var light = Regex.Match(html, @"\}:root\{--accent:(#[0-9A-F]{6})\}|:root\{--accent:(#[0-9A-F]{6})\}").Value;
        Assert.True(FigureInks.Contrast(Regex.Match(light, "#[0-9A-F]{6}").Value, "#FFFFFF") >= 4.5);
        Assert.Contains("{:root{--accent:#FFE600}}", html);
    }

    [Fact]
    public async Task Every_template_makes_a_web_page()
    {
        foreach (var look in DocumentLook.BuiltIn)
        {
            var html = await File.ReadAllTextAsync(await Saved(ExportFormat.Html, look, look.Name + ".html"));
            Assert.Equal(8, Regex.Matches(html, "<img [^>]*src=\"data:image/png;base64,").Count);
            Assert.Equal(look.Cover, html.Contains("class=\"cover\"", StringComparison.Ordinal));
            Assert.Equal(look.Details ? 9 : 0, Regex.Matches(html, "<details").Count);
            Assert.Equal(look.Layout == DocumentLayout.Checklist ? 9 : 0, Regex.Matches(html, "type=\"checkbox\"").Count);
            Assert.DoesNotMatch("(src|href)=\"http", html);
        }
    }

    [Fact]
    public void Without_a_template_a_web_page_is_as_before()
    {
        var html = HtmlDocumentWriter.Write(_session, new Dictionary<int, string>());
        Assert.Equal(html, HtmlDocumentWriter.Write(_session, new Dictionary<int, string>(), null, DocumentLook.Plain));
        Assert.DoesNotContain("@page", html);
        Assert.Contains("--accent:#005fb8", html);
    }

    // ------------------------------------------------------------------ the template itself

    [Fact]
    public void A_template_is_kept_in_a_file_and_found_by_its_name()
    {
        var own = new DocumentLook { Name = "Our brand", Accent = "#0B6E4F", Letters = DocumentLetters.Serif, Layout = DocumentLayout.Side, Header = "{title} | {date}" };
        own.Save(Path.Combine(_dir.Path, "brand.look.json"));
        File.WriteAllText(Path.Combine(_dir.Path, "broken.look.json"), "{ \"schema\": \"clicktrail.look.v1\", \"look\": { \"name\": \"X\", \"accent\": \"green\" } }");
        Assert.Equal(own, DocumentLook.Load(Path.Combine(_dir.Path, "brand.look.json")));
        Assert.Equal(own, Assert.Single(DocumentLook.Own(_dir.Path)));
        Assert.Equal(own, DocumentLook.Find("our BRAND", _dir.Path));
        Assert.Equal(own, DocumentLook.Find(Path.Combine(_dir.Path, "brand.look.json"), "C:\\nowhere"));
        Assert.Equal("Handout", DocumentLook.Find("handout", _dir.Path).Name);
        Assert.Contains("There are: Our brand, Plain, Work instruction", Assert.Throws<InvalidDataException>(() => DocumentLook.Find("Poster", _dir.Path)).Message);
        Assert.Contains("green", Assert.Throws<InvalidDataException>(() => DocumentLook.Load(Path.Combine(_dir.Path, "broken.look.json"))).Message);
        Assert.Throws<InvalidDataException>(() => DocumentLook.FromJson("{ \"schema\": \"clicktrail.video.v1\" }"));
        Assert.Throws<InvalidDataException>(() => DocumentLook.FromJson("not json"));
        Assert.All(DocumentLook.BuiltIn, l => { Assert.Empty(l.Validate()); Assert.Null(l.Accent); Assert.Equal(l, DocumentLook.FromJson(l.ToJson())); });
        Assert.Equal("#0B6E4F", DocumentLook.BuiltIn[1].WithColoursOf(own).Accent);
    }

    [Fact]
    public void The_lines_of_a_page_fill_in_their_words()
    {
        Assert.Equal(("a", "", "b"), DocumentLook.Sides("a | b"));
        Assert.Equal(("a", "b", "c"), DocumentLook.Sides("a|b|c"));
        Assert.Equal(("", "", ""), DocumentLook.Sides(null));
        // A title with one of the words in it stays as it is.
        Assert.Equal("How {page} works, 3 of 9", DocumentLook.Fill("{title}, {page} of {pages}", "How {page} works", null, SampleSessions.Start, 3, 9));
        Assert.Equal("2026-01-15", DocumentLook.Fill("{author} {date}", "T", null, SampleSessions.Start));
        Assert.Contains(new DocumentLook { Header = "a|b|c|d" }.Validate(), e => e.Contains("three parts", StringComparison.Ordinal));
        Assert.NotEmpty(SettingsValidator.Validate(new RecorderSettings { Look = new DocumentLook { Accent = "blue-ish" } }));
    }
}
