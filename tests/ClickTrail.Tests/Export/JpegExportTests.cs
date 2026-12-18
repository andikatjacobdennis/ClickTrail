using System.IO.Compression;
using System.Text;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Screenshots saved as JPEG in documents: smaller files, right names and types in every format.</summary>
public sealed class JpegExportTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    /// <summary>A recording whose first step has a 1600 × 800 screenshot with a smooth colour gradient.</summary>
    private (FileRecordingStore Store, RecordingSession Session) Session()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        var session = SampleSessions.ThreeSteps();
        session.Id = Guid.NewGuid();
        store.Create(session);
        using (var f = CapturedFrame.Allocate(new PixelRect(0, 0, 1600, 800)))
        {
            for (int i = 0; i < f.Pixels.Length; i += 4)
            {
                int p = i / 4, x = p % 1600, y = p / 1600;
                f.Pixels[i] = (byte)(x * 255 / 1599); f.Pixels[i + 1] = (byte)(y * 255 / 799); f.Pixels[i + 2] = (byte)((x + y) * 255 / 2398);
                f.Pixels[i + 3] = 255;
            }
            using var s = store.CreateScreenshot(session.Id, 1, out var rel);
            new WicPngEncoder().EncodePng(f, s);
            session.Steps[0].ScreenshotFile = rel;
        }
        session.Steps[1].ScreenshotStatus = ScreenshotStatus.Disabled;
        session.Steps[1].ScreenshotFile = null;
        store.Save(session);
        return (store, session);
    }

    private static string StoredPng(FileRecordingStore store, RecordingSession session) =>
        store.ResolveScreenshot(session.Id, session.Steps[0].ScreenshotFile)!;

    [Fact]
    public async Task Markdown_gets_jpg_files_that_are_much_smaller_and_linked_by_their_real_names()
    {
        var (store, session) = Session();
        var exporter = new RecordingExporter(store, null, new ImageResizer());
        var md = await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "guide.md"), ExportFormat.Markdown, JpegQuality: 80));
        var folder = Path.GetDirectoryName(md.OutputPath)!;
        var jpg = Path.Combine(folder, "screenshots", "step-0001.jpg");

        Assert.True(File.Exists(jpg));
        Assert.False(File.Exists(Path.Combine(folder, "screenshots", "step-0001.png")));
        Assert.True(ExportImages.IsJpeg(jpg));
        Assert.Equal((1600, 800), ExportImages.Size(File.ReadAllBytes(jpg)));
        Assert.True(new FileInfo(jpg).Length * 2 < new FileInfo(StoredPng(store, session)).Length, "the JPEG should be much smaller than the PNG");
        var text = File.ReadAllText(md.OutputPath);
        Assert.Contains("screenshots/step-0001.jpg", text);
        Assert.DoesNotContain("step-0001.png", text);
        Assert.Contains("screenshots/step-0001.jpg", File.ReadAllText(Path.Combine(folder, "guide.steps.json")));
    }

    [Fact]
    public void Transparent_pixels_become_white_in_the_jpeg()
    {
        var png = Path.Combine(_dir.Path, "alpha.png");
        var jpg = Path.Combine(_dir.Path, "alpha.jpg");
        byte[] pixel = new byte[3];
        StaTest.Run(() =>
        {
            const int w = 200, h = 100;
            var px = new byte[w * h * 4];
            for (int i = 0; i < px.Length; i += 4) { px[i] = 20; px[i + 1] = 40; px[i + 2] = 60; px[i + 3] = (byte)((i / 4) % w < 100 ? 0 : 255); }
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(
                w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, w * 4)));
            using (var fs = File.Create(png)) enc.Save(fs);
        });
        Assert.True(new ImageResizer().Encode(png, 0, 95, jpg)); // on this (non-UI) thread, as exports run
        StaTest.Run(() =>
        {
            using var fs = File.OpenRead(jpg);
            var frame = System.Windows.Media.Imaging.BitmapDecoder.Create(fs, System.Windows.Media.Imaging.BitmapCreateOptions.None,
                System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0];
            var bgr = new System.Windows.Media.Imaging.FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Bgr24, null, 0);
            bgr.CopyPixels(new System.Windows.Int32Rect(40, 50, 1, 1), pixel, 3, 0);
        });
        Assert.True(ExportImages.IsJpeg(jpg));
        Assert.All(pixel, b => Assert.True(b > 235, $"expected white, got {b}"));
    }
    [Fact]
    public async Task Width_limit_and_jpeg_work_together()
    {
        var (store, session) = Session();
        var exporter = new RecordingExporter(store, null, new ImageResizer());
        var zip = await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "both.zip"), ExportFormat.MarkdownZip,
            MaxImageWidth: 800, JpegQuality: 85));
        using var archive = ZipFile.OpenRead(zip.OutputPath);
        var entry = archive.Entries.Single(e => e.FullName.EndsWith("screenshots/step-0001.jpg", StringComparison.Ordinal));
        using var ms = new MemoryStream();
        using (var es = entry.Open()) es.CopyTo(ms);
        Assert.Equal((800, 400), ExportImages.Size(ms.ToArray()));
        Assert.DoesNotContain(archive.Entries, e => e.FullName.EndsWith(".png", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Word_document_stores_jpeg_pictures_with_the_jpeg_content_type()
    {
        var (store, session) = Session();
        var exporter = new RecordingExporter(store, null, new ImageResizer());
        var docx = await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "guide.docx"), ExportFormat.Docx, JpegQuality: 85));
        using var archive = ZipFile.OpenRead(docx.OutputPath);
        Assert.Contains(archive.Entries, e => e.FullName == "word/media/image1.jpeg");
        string Read(string name) { using var r = new StreamReader(archive.GetEntry(name)!.Open()); return r.ReadToEnd(); }
        Assert.Contains("Extension=\"jpeg\" ContentType=\"image/jpeg\"", Read("[Content_Types].xml"));
        Assert.Contains("Target=\"media/image1.jpeg\"", Read("word/_rels/document.xml.rels"));
    }

    [Fact]
    public async Task Pdf_embeds_the_jpeg_as_it_is()
    {
        var (store, session) = Session();
        var exporter = new RecordingExporter(store, null, new ImageResizer());
        var pdf = await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "guide.pdf"), ExportFormat.Pdf, JpegQuality: 85));
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(pdf.OutputPath));
        Assert.Contains("/Filter /DCTDecode", text);
        Assert.Contains("/Width 1600 /Height 800", text);

        var png = await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "plain.pdf"), ExportFormat.Pdf));
        Assert.DoesNotContain("/DCTDecode", Encoding.Latin1.GetString(File.ReadAllBytes(png.OutputPath)));
        Assert.True(new FileInfo(pdf.OutputPath).Length < new FileInfo(png.OutputPath).Length);
    }

    [Fact]
    public async Task Web_page_web_archive_and_web_zip_name_the_jpeg_type()
    {
        var (store, session) = Session();
        var exporter = new RecordingExporter(store, null, new ImageResizer());
        var html = await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "guide.html"), ExportFormat.Html, JpegQuality: 85));
        Assert.Contains("data:image/jpeg;base64,", File.ReadAllText(html.OutputPath));

        var htmlZip = await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "web.zip"), ExportFormat.HtmlZip, JpegQuality: 85));
        using (var archive = ZipFile.OpenRead(htmlZip.OutputPath))
        {
            Assert.Contains(archive.Entries, e => e.FullName.EndsWith("screenshots/step-0001.jpg", StringComparison.Ordinal));
            var page = archive.Entries.Single(e => e.FullName.EndsWith(".html", StringComparison.Ordinal));
            using var r = new StreamReader(page.Open());
            Assert.Contains("screenshots/step-0001.jpg", r.ReadToEnd());
        }

        var mht = await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "archive.zip"), ExportFormat.MhtmlZip, JpegQuality: 85));
        using (var archive = ZipFile.OpenRead(mht.OutputPath))
        {
            using var r = new StreamReader(archive.Entries.Single(e => e.FullName.EndsWith(".mht", StringComparison.Ordinal)).Open());
            var text = r.ReadToEnd();
            Assert.Contains("Content-Type: image/jpeg", text);
            Assert.Contains("Content-Location: step-0001.jpg", text);
        }
    }

    [Fact]
    public async Task Projects_keep_the_original_png()
    {
        var (store, session) = Session();
        var exporter = new RecordingExporter(store, null, new ImageResizer());
        var project = await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "p.ctrail"), ExportFormat.Project, JpegQuality: 85));
        using var doc = ProjectFile.Open(project.OutputPath);
        Assert.False(ExportImages.IsJpeg(doc.ReadScreenshot(1)!));
    }

    [Fact]
    public async Task Without_jpeg_nothing_changes()
    {
        var (store, session) = Session();
        var exporter = new RecordingExporter(store, null, new ImageResizer());
        var md = await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "png.md"), ExportFormat.Markdown));
        var png = Path.Combine(Path.GetDirectoryName(md.OutputPath)!, "screenshots", "step-0001.png");
        Assert.True(File.Exists(png));
        Assert.Equal(new FileInfo(StoredPng(store, session)).Length, new FileInfo(png).Length);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(30, true)]
    [InlineData(85, true)]
    [InlineData(100, true)]
    [InlineData(29, false)]
    [InlineData(101, false)]
    [InlineData(-1, false)]
    public void Jpeg_quality_setting_is_validated(int quality, bool valid)
    {
        var errors = SettingsValidator.Validate(new RecorderSettings { JpegQuality = quality });
        Assert.Equal(valid, !errors.Any(e => e.Contains("JPEG", StringComparison.Ordinal)));
    }

    [Fact]
    public void Jpeg_size_is_read_from_the_frame_header_and_damaged_data_is_refused()
    {
        // A byte array, not a string: in a string "\x04ab" would be read as the one character U+04AB.
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x04, (byte)'a', (byte)'b', 0xFF, 0xC0, 0x00, 0x11, 0x08, 0x01, 0x2C, 0x02, 0x58,
                       0x03, 0x01, 0x22, 0x00, 0x02, 0x11, 0x01, 0x03, 0x11, 0x01];
        Assert.Equal((600, 300), ExportImages.Size(jpeg));
        Assert.Throws<InvalidDataException>(() => ExportImages.Size(Encoding.Latin1.GetBytes("\xFF\xD8\xFF\xDA\x00\x02")));
        Assert.Throws<InvalidDataException>(() => ExportImages.Size(new byte[] { 1, 2, 3 }));
    }
}
