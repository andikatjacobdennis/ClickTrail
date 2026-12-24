using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Documents in scripts whose letters join, change or run from right to left.</summary>
public sealed partial class PdfScriptsTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    /// <summary>"Click the Save button" in many languages, more or less; some with numbers and names of another script in between.</summary>
    public static readonly (string Script, string Text)[] Samples =
    {
        ("Arabic", "انقر فوق الزر «حفظ» ثم اكتب 2026 في الحقل"),
        ("Arabic with vowel signs", "بِسْمِ ٱللَّهِ الرَّحْمَٰنِ"),
        ("Persian", "روی دکمهٔ ذخیره کلیک کنید (Save)"),
        ("Hebrew", "לחץ על הלחצן «שמור» ואז על OK"),
        ("Hebrew with points", "שָׁלוֹם עֲלֵיכֶם"),
        ("Hindi", "सहेजें बटन पर क्लिक करें, फिर क्षेत्र चुनें"),
        ("Bengali", "সংরক্ষণ বোতামে ক্লিক করুন"),
        ("Tamil", "சேமி பொத்தானைக் கிளிக் செய்யவும்"),
        ("Telugu", "సేవ్ బటన్‌ను క్లిక్ చేయండి"),
        ("Malayalam", "സേവ് ബട്ടണിൽ ക്ലിക്ക് ചെയ്യുക"),
        ("Gujarati", "સાચવો બટન પર ક્લિક કરો"),
        ("Punjabi", "ਸੇਵ ਬਟਨ 'ਤੇ ਕਲਿੱਕ ਕਰੋ"),
        ("Sinhala", "සුරකින්න බොත්තම ක්ලික් කරන්න"),
        ("Thai", "คลิกปุ่มบันทึก แล้วเลือกพื้นที่"),
        ("Lao", "ຄລິກປຸ່ມບັນທຶກ"),
        ("Khmer", "ចុចប៊ូតុងរក្សាទុក"),
        ("Burmese", "သိမ်းရန် ခလုတ်ကို နှိပ်ပါ"),
        ("Tibetan", "ཉར་ཚགས་བྱེད་པའི་མཐེབ་གནོན།"),
        ("Accents of two signs", "Tiếng Việt: Nhấp vào nút Lưu, e\u0301 a\u0308 o\u0302\u0301"),
    };

    [Fact]
    public void Scripts_are_told_apart_by_what_they_need()
    {
        Assert.True(Scripts.RunsRightToLeft("  «שמור» Save"));
        Assert.True(Scripts.RunsRightToLeft("12) حفظ"));
        Assert.False(Scripts.RunsRightToLeft("Save (שמור)"));
        Assert.False(Scripts.RunsRightToLeft("12 (3)"));
        Assert.False(Scripts.RunsRightToLeft(null));
        Assert.Equal((-1, 1, 0), (Scripts.Direction("(5) שמור"), Scripts.Direction("5 Saves"), Scripts.Direction("12:30 (5)")));
        Assert.Equal("\u202AOrders (12)\u202C", Scripts.Within("Orders (12)"));
        Assert.Equal("حفظ", Scripts.Within("حفظ"));
        Assert.Equal("12", Scripts.Within("12"));
        foreach (var plain in new[] { "Click “Save” – 12 €", "Übersicht, où, ñ", "Отчёт", "Αναφορά", "报告", "レポート", "보고서", "", null }) Assert.False(Scripts.NeedShaping(plain));
        Assert.All(Samples, s => Assert.True(Scripts.NeedShaping(s.Text), s.Script));
    }

    [Fact]
    public void A_sentence_ends_the_way_its_script_ends_one()
    {
        foreach (var (text, ended) in new[]
        {
            ("Click Save", "Click Save."), ("Click “Save”", "Click “Save”."), ("Done…", "Done…"), ("Click “Save?”", "Click “Save?”"), ("Really?", "Really?"), ("Step 4", "Step 4."), ("(Click Save.)", "(Click Save.)"),
            ("सहेजें पर क्लिक करें", "सहेजें पर क्लिक करें।"), ("सहेजें।", "सहेजें।"), ("点击保存", "点击保存。"), ("保存をクリック", "保存をクリック。"), ("저장을 클릭", "저장을 클릭."), ("คลิกปุ่ม", "คลิกปุ่ม"),
            ("انقر فوق «حفظ»", "انقر فوق «حفظ»."), ("هل تريد المتابعة؟", "هل تريد المتابعة؟"), ("နှိပ်ပါ", "နှိပ်ပါ။"), ("Нажмите", "Нажмите."), ("", ""), ("…", "…"), ("—", "—."),
        }) Assert.Equal(ended, Scripts.Sentence(text));
    }

    [Fact]
    public void Every_glyph_lands_where_the_system_draws_it()
    {
        var fonts = new SystemPdfFonts();
        const double em = 100;
        foreach (var (script, text) in Samples)
        {
            foreach (var style in new[] { 0, 1, 2, 4 })
            {
                bool right = Scripts.RunsRightToLeft(text);
                var line = ((IPdfFontProvider)fonts).Shape(text, style, right);
                Assert.True(line is not null, script);
                Assert.DoesNotContain(line.Clusters, c => c.Glyphs.Any(g => g.Glyph == 0));
                var family = new Typeface(new FontFamily(style == 4 ? "Times New Roman" : "Segoe UI"), style == 2 ? FontStyles.Italic : FontStyles.Normal, style == 1 ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
                var drawn = new FormattedText(text, CultureInfo.InvariantCulture, right ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, family, em, Brushes.Black, null, TextFormattingMode.Ideal, 1);
                var expected = drawn.BuildGeometry(new Point(right ? drawn.WidthIncludingTrailingWhitespace : 0, 0));
                var made = new GeometryGroup { FillRule = FillRule.Nonzero };
                foreach (var cluster in line.Clusters)
                    foreach (var g in cluster.Glyphs)
                    {
                        var outline = ((SystemPdfFonts.Face)cluster.Face).Outline(g.Glyph, em).Clone();
                        outline.Transform = new TranslateTransform(g.X * em, drawn.Baseline - g.Up * em);
                        made.Children.Add(outline);
                    }
                Assert.Equal(drawn.WidthIncludingTrailingWhitespace / em, line.Width, 3);
                Rect a = expected.Bounds, b = made.Bounds;
                Assert.True(Math.Abs(a.Left - b.Left) < 0.2 && Math.Abs(a.Right - b.Right) < 0.2 && Math.Abs(a.Top - b.Top) < 0.2 && Math.Abs(a.Bottom - b.Bottom) < 0.2, $"{script}, style {style}: {a} and {b}");
                // Not only the edges: what is covered by one and not by the other is next to nothing.
                double differs = Geometry.Combine(expected, made, GeometryCombineMode.Xor, null).GetArea(), all = expected.GetArea();
                Assert.True(differs < all * 0.02, $"{script}, style {style}: {differs:0} of {all:0} differ");
            }
        }
    }

    [Fact]
    public async Task The_text_comes_back_out_of_the_file()
    {
        var (store, session) = Guide("Steps in many scripts", Samples.Select(s => s.Text), language: null);
        var result = await new RecordingExporter(store, fonts: new SystemPdfFonts()).ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "Scripts.pdf"), ExportFormat.Pdf));
        var file = File.ReadAllBytes(result.OutputPath);
        Assert.True(file.Length < 3 * 1024 * 1024, $"only the glyphs used are embedded: {file.Length}");
        var lines = PdfText.Lines(file);
        foreach (var (script, text) in Samples)
        {
            // Lines are stored as they are seen; a reader turns those from right to left round again. So the letters are compared, whatever their order.
            string Letters(string s) => string.Concat(s.Where(char.IsLetter).Order());
            Assert.True(lines.Any(l => Letters(l) == Letters(text)), script + ": " + string.Join(" | ", lines.Where(l => l.Any(c => c > 0x500)).Take(40)));
        }
        Assert.Contains(lines, l => l.Contains("सहेजें बटन पर क्लिक करें, फिर क्षेत्र चुनें", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains(string.Concat("לחץ על הלחצן".Reverse()), StringComparison.Ordinal));
        await Look(result.OutputPath, "pdf-scripts");
    }

    [Fact]
    public async Task A_guide_from_right_to_left_has_its_pages_the_other_way_round()
    {
        var (store, session) = Guide("تقرير الطلبات", new[] { "انقر فوق الزر «حفظ»", "Open the page “Orders” (12)", "اكتب الاسم ثم اضغط على المفتاح Enter للمتابعة إلى الصفحة التالية من الطلبات حيث يمكنك إضافة طلب جديد أو تعديل طلب موجود" }, "ar");
        session.FixedWords = new Dictionary<string, string> { ["Step {0} — {1}"] = "الخطوة {0} — {1}", ["Page {0} of {1}"] = "صفحة {0} من {1}", ["Additional details"] = "تفاصيل إضافية", ["Time"] = "الوقت" };
        session.Steps[1].Comment = "ملاحظة: هذا النص تعليق على الخطوة الثانية.";
        var result = await new RecordingExporter(store, fonts: new SystemPdfFonts()).ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "Arabic.pdf"), ExportFormat.Pdf));
        string raw = Encoding.Latin1.GetString(File.ReadAllBytes(result.OutputPath));
        Assert.Contains("/Direction /R2L", raw, StringComparison.Ordinal);
        Assert.Contains("/Lang (ar", raw, StringComparison.Ordinal);
        // Its lines end at the right margin, and the page number stands on the left.
        var placed = PdfText.Placed(File.ReadAllBytes(result.OutputPath));
        Assert.All(placed.Where(p => p.Text.Contains("Orders", StringComparison.Ordinal)), p => Assert.True(p.X > 250, p.X + " " + p.Text));
        // A sentence in English keeps its brackets where they belong, by itself and after Arabic words.
        Assert.True(placed.Count(p => p.Text.Contains("Open the page “Orders” (12)", StringComparison.Ordinal)) == 2, string.Join(" | ", placed.Where(p => p.Text.Contains("Orders", StringComparison.Ordinal))));
        Assert.Equal(48, placed.Where(p => p.Y < 40).Select(p => p.X).First(), 0.5);
        await Look(result.OutputPath, "pdf-arabic");

        // The same words in a guide without a language: a paragraph that begins that way stands on the right, the others stay.
        var (plainStore, plain) = Guide("Report", new[] { "انقر فوق الزر «حفظ»", "Open the page" }, null);
        var mixed = await new RecordingExporter(plainStore, fonts: new SystemPdfFonts()).ExportAsync(new ExportRequest(plain, Path.Combine(_dir.Path, "Mixed.pdf"), ExportFormat.Pdf));
        var both = PdfText.Placed(File.ReadAllBytes(mixed.OutputPath));
        Assert.Contains(both, p => p.Text.Contains("Open the page", StringComparison.Ordinal) && Math.Abs(p.X - 48) < 0.5);
        Assert.Contains(both, p => p.Text.Any(c => Scripts.IsRightToLeft(c)) && p.X > 250);
        Assert.DoesNotContain("/Direction", Encoding.Latin1.GetString(File.ReadAllBytes(mixed.OutputPath)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Web_pages_and_documents_say_which_way_a_text_runs()
    {
        var steps = new[] { "انقر فوق الزر «حفظ» (12)", "Open the page “Orders” (12)", "12 (3)" };
        foreach (var language in new[] { null, "ar" })
        {
            var (store, session) = Guide("Orders", steps, language);
            session.Steps[1].Comment = language is null ? "ملاحظة (1)." : "Look at “Total” (all).";
            string there = language is null ? "rtl" : "ltr", other = language is null ? "ltr" : "rtl";
            async Task<string> Made(ExportFormat format, string name) => (await new RecordingExporter(store).ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, name + language + ".x"), format))).OutputPath;

            foreach (bool plain in new[] { true, false })
            {
                var file = await Made(plain ? ExportFormat.Html : ExportFormat.MhtmlZip, "page");
                string page;
                if (plain) page = await File.ReadAllTextAsync(file);
                else
                {
                    using var packed = ZipFile.OpenRead(file);
                    using var reader = new StreamReader(packed.Entries.Single().Open());
                    var part = Regex.Match(await reader.ReadToEndAsync(), @"recording\.htm\s+([A-Za-z0-9+/=\s]+?)\r?\n--").Groups[1].Value;
                    page = Encoding.UTF8.GetString(Convert.FromBase64String(part.Replace("\r", "", StringComparison.Ordinal).Replace("\n", "", StringComparison.Ordinal)));
                }
                Assert.Contains($"dir=\"{there}\"", page, StringComparison.Ordinal);
                Assert.DoesNotContain($"{(plain ? "class=\"action\"" : "<td")} dir=\"{other}\"", page, StringComparison.Ordinal);
                if (plain)
                {
                    Assert.Single(Regex.Matches(page, $"<p class=\"action\" dir=\"{there}\">"));
                    Assert.Contains($"<bdi dir=\"{there}\">", page, StringComparison.Ordinal);
                    Assert.Contains("<p class=\"action\">12 (3).</p>", page, StringComparison.Ordinal);
                    Assert.Equal(language is not null, page.Contains("main [dir=ltr]{text-align:right}", StringComparison.Ordinal));
                }
            }

            using var zip = ZipFile.OpenRead(await Made(ExportFormat.Docx, "document"));
            string Read(string name) { using var r = new StreamReader(zip.GetEntry(name)!.Open()); return r.ReadToEnd(); }
            foreach (var part in new[] { "word/document.xml", "word/styles.xml" })
                foreach (var e in System.Xml.Linq.XDocument.Parse(Read(part)).Descendants().Where(e => DocumentLookTests.Orders.ContainsKey(e.Name.LocalName)))
                {
                    var places = e.Elements().Select(c => Array.IndexOf(DocumentLookTests.Orders[e.Name.LocalName], c.Name.LocalName)).ToList();
                    Assert.True(places.All(p => p >= 0) && places.SequenceEqual(places.Order()), $"{part}: {e}");
                }
            var doc = Read("word/document.xml");
            var styles = Read("word/styles.xml");
            var said = Regex.Match(doc, "<w:p>(?:(?!</w:p>).)*?>" + Regex.Escape(steps[language is null ? 0 : 1]) + "\\.</w:t></w:r></w:p>").Value;
            Assert.Contains(language is null ? "<w:pPr><w:bidi/></w:pPr><w:r><w:rPr><w:rtl/></w:rPr>" : "<w:pPr><w:bidi w:val=\"0\"/><w:jc w:val=\"right\"/></w:pPr><w:r><w:rPr><w:rtl w:val=\"0\"/></w:rPr>", said, StringComparison.Ordinal);
            Assert.Contains("<w:p><w:r><w:t xml:space=\"preserve\">12 (3).</w:t></w:r></w:p>", doc, StringComparison.Ordinal);
            Assert.Equal(language is not null, doc.Contains("<w:bidiVisual/>", StringComparison.Ordinal));
            // A heading keeps its size and weight in every script.
            Assert.Contains("<w:b/><w:bCs/><w:color w:val=\"1A1A1A\"/><w:sz w:val=\"26\"/><w:szCs w:val=\"26\"/>", styles, StringComparison.Ordinal);
            Assert.Equal(language is not null, styles.Contains("<w:szCs w:val=\"21\"/><w:rtl/><w:lang w:val=\"ar\" w:bidi=\"ar\"/>", StringComparison.Ordinal));
            Assert.Contains(language is null ? "<w:pBdr><w:left " : "<w:pBdr><w:right ", styles, StringComparison.Ordinal);
            if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } dir) foreach (var file in Directory.GetFiles(_dir.Path, "page*.html")) File.Copy(file, Path.Combine(dir, "way-" + language + ".html"), true);
        }
    }

    [Fact]
    public void A_long_word_is_never_cut_between_a_letter_and_its_mark()
    {
        string word = string.Concat(Enumerable.Repeat("ก\u0E34\u0E48", 60));
        var lines = PdfDocumentWriter.Wrap(word, PdfDocumentWriter.Font.Regular, 10, 77, (s, _, size) => s.Length * size * 0.31);
        Assert.Equal(word, string.Concat(lines));
        Assert.True(lines.Count > 3);
        Assert.All(lines, l => Assert.Equal('ก', l[0]));
        // One letter wider than the room stays whole, and the work ends.
        Assert.Equal(new[] { "ก\u0E34\u0E48" }, PdfDocumentWriter.Wrap("ก\u0E34\u0E48", PdfDocumentWriter.Font.Regular, 10, 1, (s, _, size) => s.Length * size));
    }

    private (FileRecordingStore, RecordingSession) Guide(string title, IEnumerable<string> steps, string? language)
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store" + Guid.NewGuid().ToString("N")[..6]));
        var session = new RecordingSession { Id = Guid.NewGuid(), StartedAt = SampleSessions.Start, Title = title, Language = language };
        foreach (var text in steps)
            session.Steps.Add(new RecordedStep
            {
                Number = session.Steps.Count + 1, Action = ActionKind.LeftClick, Description = text, DescriptionEdited = true, ScreenshotStatus = ScreenshotStatus.Disabled, Timestamp = SampleSessions.Start,
            });
        store.Create(session);
        store.Save(session);
        return (store, session);
    }

    private static async Task Look(string file, string name)
    {
        var pdf = await PdfPages.OpenAsync(file);
        var png = await PdfPages.PngAsync(pdf);
        Assert.True(png.Length > 5000);
        if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        await File.WriteAllBytesAsync(Path.Combine(dir, name + ".png"), png);
        File.Copy(file, Path.Combine(dir, name + ".pdf"), true);
    }

    /// <summary>A small reader for ClickTrail's own PDFs: the text of each line and where it begins.</summary>
    internal static partial class PdfText
    {
        public static IReadOnlyList<string> Lines(byte[] file) => Placed(file).Select(p => p.Text).ToList();

        public static IReadOnlyList<(string Text, double X, double Y)> Placed(byte[] file)
        {
            string raw = Encoding.Latin1.GetString(file);
            var objects = Object().Matches(raw).ToDictionary(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), m => (m.Groups[2].Index, m.Groups[2].Length));
            string Body(int id) => raw.Substring(objects[id].Index, objects[id].Length);
            string Unpacked(int id)
            {
                var body = Body(id);
                int at = body.IndexOf("stream\n", StringComparison.Ordinal) + 7, length = int.Parse(Regex.Match(body, @"/Length (\d+)").Groups[1].Value, CultureInfo.InvariantCulture);
                using var z = new ZLibStream(new MemoryStream(file, objects[id].Index + at, length), CompressionMode.Decompress);
                return new StreamReader(z, Encoding.Latin1).ReadToEnd();
            }
            var lines = new List<(string, double, double)>();
            foreach (int page in objects.Keys.Where(k => Body(k).Contains("/Type /Page ", StringComparison.Ordinal)).Order())
            {
                var body = Body(page);
                var maps = new Dictionary<string, Dictionary<string, string>>();
                foreach (Match f in Regex.Matches(body, @"/(U\d+) (\d+) 0 R"))
                {
                    int map = int.Parse(Regex.Match(Body(int.Parse(f.Groups[2].Value, CultureInfo.InvariantCulture)), @"/ToUnicode (\d+)").Groups[1].Value, CultureInfo.InvariantCulture);
                    maps[f.Groups[1].Value] = Regex.Matches(Unpacked(map), @"<([0-9A-F]{4})> <([0-9A-F]+)>\n").GroupBy(m => m.Groups[1].Value)
                        .ToDictionary(g => g.Key, g => Encoding.BigEndianUnicode.GetString(Convert.FromHexString(g.First().Groups[2].Value)));
                }
                string content = Unpacked(int.Parse(Regex.Match(body, @"/Contents (\d+)").Groups[1].Value, CultureInfo.InvariantCulture));
                foreach (Match line in Regex.Matches(content, @"BT \S+ \S+ \S+ rg (?:\S+ \S+ \S+ RG )?(\S+) (\S+) Td (.*?) ET\n", RegexOptions.Singleline))
                {
                    var text = new StringBuilder();
                    Dictionary<string, string>? font = null;
                    string? instead = null;
                    foreach (Match op in Regex.Matches(line.Groups[3].Value, @"/(\w+) \S+ Tf|/ActualText <FEFF([0-9A-F]*)>|(EMC)|<([0-9A-F]+)>|\((.*?)\) Tj"))
                    {
                        if (op.Groups[1].Success) font = maps.GetValueOrDefault(op.Groups[1].Value);
                        else if (op.Groups[2].Success) instead = Encoding.BigEndianUnicode.GetString(Convert.FromHexString(op.Groups[2].Value));
                        else if (op.Groups[3].Success) { text.Append(instead); instead = null; }
                        else if (op.Groups[5].Success) text.Append(op.Groups[5].Value);
                        else if (instead is null) foreach (var glyph in op.Groups[4].Value.Chunk(4)) text.Append(font!.GetValueOrDefault(new string(glyph), "\uFFFD"));
                    }
                    lines.Add((text.ToString(), double.Parse(line.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(line.Groups[2].Value, CultureInfo.InvariantCulture)));
                }
            }
            return lines;
        }

        [GeneratedRegex(@"\n(\d+) 0 obj\n(.*?)\nendobj", RegexOptions.Singleline)]
        private static partial Regex Object();
    }
}
