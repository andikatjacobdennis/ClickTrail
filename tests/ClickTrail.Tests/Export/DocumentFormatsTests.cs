using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Export;
using ClickTrail.Presentation.Services;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>DOCX, PDF, single-file HTML and HTML ZIP exports, with real PNG screenshots.</summary>
public sealed class DocumentFormatsTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FileRecordingStore _store;
    private readonly RecordingSession _session;
    private readonly RecordingExporter _exporter;
    private readonly string _out;

    public DocumentFormatsTests()
    {
        _store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        _session = SampleSessions.ThreeSteps();
        _session.Id = Guid.NewGuid();
        _session.Title = "Save a report";
        _session.Author = "Docs team";
        _session.Summary = "How to save the weekly report.";
        _session.Steps.Add(new RecordedStep
        {
            Number = 4, Action = ActionKind.Note, Description = "Tip: <b>keep</b> a copy & check “quotes”.", DescriptionEdited = true,
            ScreenshotStatus = ScreenshotStatus.NotApplicable, Timestamp = _session.StartedAt.AddSeconds(30), Elapsed = TimeSpan.FromSeconds(30),
        });
        _store.Create(_session);
        WritePng(1, 320, 200);
        WritePng(2, 1600, 900);
        _store.Save(_session);
        _exporter = new RecordingExporter(_store);
        _out = Path.Combine(_dir.Path, "out Ü");
        Directory.CreateDirectory(_out);
    }

    public void Dispose() => _dir.Dispose();

    private void WritePng(int step, int w, int h)
    {
        using var frame = CapturedFrame.Allocate(new ClickTrail.Core.Model.PixelRect(0, 0, w, h));
        for (int i = 0; i < frame.Pixels.Length; i += 4) { frame.Pixels[i] = 200; frame.Pixels[i + 1] = 120; frame.Pixels[i + 2] = 40; frame.Pixels[i + 3] = 255; }
        using var s = _store.CreateScreenshot(_session.Id, step, out var rel);
        new WicPngEncoder().EncodePng(frame, s);
        _session.Steps[step - 1].ScreenshotFile = rel;
    }

    /// <summary>Keeps a copy of an exported file for a visual check when CT_SNAPSHOT_DIR is set.</summary>
    private static void Keep(string path) { var d = Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR"); if (!string.IsNullOrEmpty(d)) { Directory.CreateDirectory(d); File.Copy(path, Path.Combine(d, Path.GetFileName(path)), true); } }

    private string[] Leftovers() => Directory.GetFileSystemEntries(_out).Where(p => Path.GetFileName(p).Contains(".partial-")).ToArray();

    [Fact]
    public async Task Docx_is_a_valid_package_with_text_images_and_details_under_each_screenshot()
    {
        var result = await _exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_out, "Guide.docx"), ExportFormat.Docx));
        Keep(result.OutputPath);
        Assert.Equal(Path.Combine(_out, "Guide.docx"), result.OutputPath);
        Assert.Equal(2, result.ScreenshotsWritten);
        Assert.Empty(Leftovers());

        using var zip = ZipFile.OpenRead(result.OutputPath);
        Assert.NotNull(zip.GetEntry("[Content_Types].xml"));
        Assert.Equal(2, zip.Entries.Count(e => e.FullName.StartsWith("word/media/", StringComparison.Ordinal)));
        string Read(string name) { using var r = new StreamReader(zip.GetEntry(name)!.Open()); return r.ReadToEnd(); }
        var docXml = Read("word/document.xml");
        var doc = XDocument.Parse(docXml);                  // well-formed
        XDocument.Parse(Read("word/styles.xml"));
        XDocument.Parse(Read("word/_rels/document.xml.rels"));
        var text = string.Concat(doc.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value));
        Assert.Contains("Save a report", text);
        Assert.Contains("By Docs team", text);
        Assert.Contains("Step 1 — Click “File”", text);
        Assert.Contains("Tip: <b>keep</b> a copy & check “quotes”.", text); // escaped in XML, intact as text

        // The details of step 1 come after its picture and before step 2's heading.
        int pic1 = docXml.IndexOf("Screenshot for step 1", StringComparison.Ordinal);
        int details1 = docXml.IndexOf("Additional details", pic1, StringComparison.Ordinal);
        int step2 = docXml.IndexOf("Step 2 —", StringComparison.Ordinal);
        Assert.True(pic1 > 0 && details1 > pic1 && details1 < step2);
        Assert.DoesNotContain("Additional details", docXml[(docXml.LastIndexOf("Step 4 —", StringComparison.Ordinal))..]); // notes have none
    }

    [Fact]
    public void Docx_images_are_scaled_to_the_page_width_keeping_their_aspect()
    {
        using var ms = new MemoryStream();
        var sources = new Dictionary<int, string>
        {
            [2] = _store.ResolveScreenshot(_session.Id, _session.Steps[1].ScreenshotFile)!,
        };
        DocxDocumentWriter.Write(ms, _session, sources);
        ms.Position = 0;
        using var zip = new ZipArchive(ms);
        using var r = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
        var xml = r.ReadToEnd();
        var m = System.Text.RegularExpressions.Regex.Match(xml, "<wp:extent cx=\"(\\d+)\" cy=\"(\\d+)\"");
        long cx = long.Parse(m.Groups[1].Value), cy = long.Parse(m.Groups[2].Value);
        Assert.Equal(5943600, cx);                       // 1600 px wide → limited to 6.5 in
        Assert.InRange(cx / (double)cy, 1.77, 1.78);     // 16:9 kept
    }

    [Fact]
    public async Task Pdf_is_written_with_pages_text_and_images()
    {
        var result = await _exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_out, "Guide"), ExportFormat.Pdf));
        Assert.Equal(Path.Combine(_out, "Guide.pdf"), result.OutputPath);
        var bytes = await File.ReadAllBytesAsync(result.OutputPath);
        Keep(result.OutputPath);
        Assert.Equal("%PDF-1.7", Encoding.ASCII.GetString(bytes, 0, 8));
        Assert.Empty(Leftovers());
        var raw = Encoding.Latin1.GetString(bytes);
        Assert.EndsWith("%%EOF\n", raw);
        AssertCrossReferenceTableIsExact(raw);
        Assert.True(System.Text.RegularExpressions.Regex.Matches(raw, @"/Type /Page ").Count >= 1);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(raw, @"/Subtype /Image").Count);
        var title = "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes("Save a report")) + ">";
        Assert.Contains("/Title " + title, raw);
    }

    /// <summary>Every xref entry must point exactly at "N 0 obj" — what PDF readers rely on to open the file.</summary>
    private static void AssertCrossReferenceTableIsExact(string raw)
    {
        int startxref = raw.LastIndexOf("startxref\n", StringComparison.Ordinal);
        long xref = long.Parse(raw[(startxref + 10)..raw.IndexOf('\n', startxref + 10)]);
        Assert.StartsWith("xref\n0 ", raw[(int)xref..]);
        var lines = raw[(int)xref..].Split('\n');
        int count = int.Parse(lines[1].Split(' ')[1]);
        for (int i = 1; i < count; i++)
        {
            long offset = long.Parse(lines[2 + i][..10]);
            Assert.StartsWith($"{i} 0 obj\n", raw[(int)offset..]);
        }
    }

    [Fact]
    public void Png_decoder_reads_the_apps_screenshots_in_rgb_order()
    {
        using var frame = CapturedFrame.Allocate(new ClickTrail.Core.Model.PixelRect(0, 0, 3, 2));
        // BGRA input: (0,0) = R50 G100 B200, the rest pure red. Screenshots are opaque.
        for (int i = 0; i < frame.Pixels.Length; i += 4) { frame.Pixels[i] = 0; frame.Pixels[i + 1] = 0; frame.Pixels[i + 2] = 255; frame.Pixels[i + 3] = 255; }
        frame.Pixels[0] = 200; frame.Pixels[1] = 100; frame.Pixels[2] = 50;
        using var ms = new MemoryStream();
        new WicPngEncoder().EncodePng(frame, ms);
        var img = PdfDocumentWriter.RgbImage.FromPng(ms.ToArray());
        Assert.Equal((3, 2), (img.Width, img.Height));
        Assert.Equal(new byte[] { 50, 100, 200 }, img.Rgb[0..3]);
        Assert.Equal(new byte[] { 255, 0, 0 }, img.Rgb[^3..]);
        Assert.Throws<InvalidDataException>(() => PdfDocumentWriter.RgbImage.FromPng(new byte[40]));
    }

    [Fact]
    public void Png_decoder_unfilters_rows_and_blends_transparency_onto_white()
    {
        // Hand-built 2×2 RGBA PNG: row 0 unfiltered, row 1 "Up"-filtered (stored as differences from row 0).
        byte[] rows =
        {
            0, 255, 0, 0, 255, 0, 0, 0, 0,          // red opaque, black fully transparent
            2, 0, 255, 0, 0, 0, 0, 0, 128,          // red+0,0+255 → (255,255,0,255); (0,0,0,128) = half-transparent black
        };
        using var z = new MemoryStream();
        using (var zl = new System.IO.Compression.ZLibStream(z, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true)) zl.Write(rows);
        static byte[] Chunk(string type, byte[] data)
        {
            var len = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(len, (uint)data.Length);
            return len.Concat(Encoding.ASCII.GetBytes(type)).Concat(data).Concat(new byte[4]).ToArray(); // CRC not checked
        }
        byte[] ihdr = { 0, 0, 0, 2, 0, 0, 0, 2, 8, 6, 0, 0, 0 };
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }
            .Concat(Chunk("IHDR", ihdr)).Concat(Chunk("IDAT", z.ToArray())).Concat(Chunk("IEND", Array.Empty<byte>())).ToArray();
        var img = PdfDocumentWriter.RgbImage.FromPng(png);
        Assert.Equal(new byte[] { 255, 0, 0, 255, 255, 255, 255, 255, 0, 127, 127, 127 }, img.Rgb);
    }

    [Fact]
    public void Pdf_text_is_escaped_and_characters_outside_the_font_become_question_marks()
    {
        Assert.Equal(@"(a \(b\) c\\d)", PdfDocumentWriter.PdfString(@"a (b) c\d"));
        Assert.Equal(@"(\223x\224)", PdfDocumentWriter.PdfString("“x”"));   // curly quotes kept (WinAnsi 0x93/0x94)
        Assert.Equal("(??)", PdfDocumentWriter.PdfString("中文"));
        var lines = PdfDocumentWriter.Wrap("one two three four five six seven eight nine ten", PdfDocumentWriter.Font.Regular, 10, 60);
        Assert.True(lines.Count > 1);
        Assert.All(lines, l => Assert.True(PdfDocumentWriter.Measure(l, PdfDocumentWriter.Font.Regular, 10) <= 60));
    }

    [Fact]
    public async Task Single_file_html_embeds_images_and_puts_details_under_each_screenshot()
    {
        var result = await _exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_out, "Guide.html"), ExportFormat.Html));
        Keep(result.OutputPath);
        var html = await File.ReadAllTextAsync(result.OutputPath);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(html, "src=\"data:image/png;base64,").Count);
        Assert.Contains("&lt;b&gt;keep&lt;/b&gt;", html);       // captured/user text is encoded
        Assert.DoesNotContain("<b>keep</b>", html);
        int img1 = html.IndexOf("Screenshot for step 1", StringComparison.Ordinal);
        int det1 = html.IndexOf("Additional details", img1, StringComparison.Ordinal);
        int step2 = html.IndexOf("id=\"step-2\"", StringComparison.Ordinal);
        Assert.True(img1 > 0 && det1 > img1 && det1 < step2);
        Assert.DoesNotContain("<h2 id=\"details\"", html);        // no details section at the end
    }

    [Fact]
    public async Task Html_zip_has_a_page_and_a_screenshots_folder_with_relative_links()
    {
        var result = await _exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_out, "Guide.zip"), ExportFormat.HtmlZip));
        using var zip = ZipFile.OpenRead(result.OutputPath);
        var names = zip.Entries.Select(e => e.FullName).OrderBy(n => n).ToArray();
        Assert.Equal(new[] { "Guide/Guide.html", "Guide/screenshots/step-0001.png", "Guide/screenshots/step-0002.png" }, names);
        using var r = new StreamReader(zip.GetEntry("Guide/Guide.html")!.Open());
        var html = r.ReadToEnd();
        Assert.Contains("src=\"screenshots/step-0001.png\"", html);
        Assert.DoesNotContain("data:image", html);
    }

    [Fact]
    public async Task A_damaged_screenshot_does_not_stop_docx_or_pdf_export()
    {
        var bad = _store.ResolveScreenshot(_session.Id, _session.Steps[0].ScreenshotFile)!;
        await File.WriteAllBytesAsync(bad, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 });
        var docx = await _exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_out, "Damaged.docx"), ExportFormat.Docx));
        var pdf = await _exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_out, "Damaged.pdf"), ExportFormat.Pdf));
        Assert.True(new FileInfo(docx.OutputPath).Length > 0);
        Assert.True(new FileInfo(pdf.OutputPath).Length > 0);
        using var zip = ZipFile.OpenRead(docx.OutputPath);
        using var r = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
        Assert.Contains("could not be included", r.ReadToEnd());
    }

    [Fact]
    public async Task Existing_files_are_never_replaced_without_confirmation()
    {
        var path = Path.Combine(_out, "Taken.pdf");
        await File.WriteAllTextAsync(path, "keep me");
        var ex = await Assert.ThrowsAsync<ExportException>(() => _exporter.ExportAsync(new ExportRequest(_session, path, ExportFormat.Pdf)));
        Assert.Equal(ExportError.DestinationExists, ex.Error);
        Assert.Equal("keep me", await File.ReadAllTextAsync(path));
        await _exporter.ExportAsync(new ExportRequest(_session, path, ExportFormat.Pdf, OverwriteConfirmed: true));
        Assert.NotEqual("keep me", await File.ReadAllTextAsync(path));
        Assert.Empty(Leftovers());
    }

    [Fact]
    public async Task Cancelling_leaves_nothing_behind()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_out, "Cancelled.docx"), ExportFormat.Docx), null, cts.Token));
        Assert.False(File.Exists(Path.Combine(_out, "Cancelled.docx")));
        Assert.Empty(Leftovers());
    }

    [Theory]
    [InlineData("C:\\x\\Guide.docx", 1, ExportFormat.Docx)]
    [InlineData("C:\\x\\Guide.pdf", 1, ExportFormat.Pdf)]
    [InlineData("C:\\x\\Guide.html", 1, ExportFormat.Html)]
    [InlineData("C:\\x\\Guide.HTM", 1, ExportFormat.Html)]
    [InlineData("C:\\x\\Guide.zip", 7, ExportFormat.HtmlZip)]
    [InlineData("C:\\x\\Guide.zip", 4, ExportFormat.MhtmlZip)]
    public void Save_dialog_maps_new_types(string path, int filter, ExportFormat expected)
        => Assert.Equal(expected, Win32FileDialogService.FormatFor(path, filter));
}
