using System.IO.Compression;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Export;
using ClickTrail.Tests.Core;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Screenshots saved as WebP: in everything that is read in a browser, and nowhere else.</summary>
public sealed class WebPExportTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    /// <summary>A recording with two screenshots of a window.</summary>
    private (FileRecordingStore Store, RecordingSession Session, uint[] Pixels, long Png) Session()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        var session = SampleSessions.ThreeSteps();
        session.Id = Guid.NewGuid();
        store.Create(session);
        uint[] pixels = [];
        byte[] png = [];
        StaTest.Run(() => (pixels, _, _, png) = WebPWriterTests.Window());
        foreach (int i in new[] { 0, 1 })
        {
            using var s = store.CreateScreenshot(session.Id, i + 1, out var file);
            s.Write(png);
            session.Steps[i].ScreenshotFile = file;
            session.Steps[i].ScreenshotStatus = ScreenshotStatus.Captured;
        }
        session.Steps[2].ScreenshotStatus = ScreenshotStatus.Disabled;
        session.Steps[2].ScreenshotFile = null;
        store.Save(session);
        return (store, session, pixels, png.Length);
    }

    private sealed class Heard : IProgress<int>
    {
        public List<int> All { get; } = [];
        public void Report(int value) => All.Add(value);
    }

    [Fact]
    public async Task Markdown_names_small_webp_files_that_are_exactly_as_sharp()
    {
        var (store, session, pixels, png) = Session();
        var heard = new Heard();
        var md = await new RecordingExporter(store, null, new ImageResizer()).ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "guide.md"), ExportFormat.Markdown, WebP: true), heard);
        var picture = Path.Combine(Path.GetDirectoryName(md.OutputPath)!, "screenshots", "step-0001.webp");
        var file = File.ReadAllBytes(picture);
        Assert.True(ExportImages.IsWebP(file));
        Assert.Equal("image/webp", ExportImages.MimeType(picture));
        Assert.Equal((1280, 800), ExportImages.Size(file));
        Assert.True(file.Length * 2 < png, $"{file.Length:N0} of {png:N0} bytes");
        if (WebPWriterTests.Read(file) is { } back) Assert.Equal(pixels, back.Pixels);
        Assert.Contains("screenshots/step-0001.webp", File.ReadAllText(md.OutputPath));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(picture)!, "*.png"));
        // Packing the pictures is the first half of the work, writing them the second.
        Assert.Equal([0, 1, 1, 2], heard.All);
    }

    [Theory]
    [InlineData(ExportFormat.Html)]
    [InlineData(ExportFormat.HtmlZip)]
    [InlineData(ExportFormat.MhtmlZip)]
    [InlineData(ExportFormat.MarkdownZip)]
    [InlineData(ExportFormat.Wiki)]
    public async Task What_is_read_in_a_browser_gets_webp_with_the_right_names_and_kinds(ExportFormat format)
    {
        var (store, session, _, png) = Session();
        var made = await new RecordingExporter(store, null, new ImageResizer()).ExportAsync(
            new ExportRequest(session, Path.Combine(_dir.Path, "guide" + (format == ExportFormat.Html ? ".html" : format == ExportFormat.Wiki ? ".wiki" : ".zip")), format, WebP: true, JpegQuality: 85));
        if (format is ExportFormat.Html)
        {
            var page = File.ReadAllText(made.OutputPath);
            Assert.Contains("data:image/webp;base64,", page);
            Assert.DoesNotContain("data:image/png", page);
            Assert.True(page.Length < png * 2, "the page should be much smaller than its two pictures as PNG");
            return;
        }
        if (format is ExportFormat.Wiki)
        {
            Assert.Equal(2, Directory.GetFiles(Path.GetDirectoryName(made.OutputPath)!, "Guide-step-*.webp").Length);
            Assert.Contains("Guide-step-0001.webp", File.ReadAllText(made.OutputPath));
            return;
        }
        using var archive = ZipFile.OpenRead(made.OutputPath);
        if (format is ExportFormat.MhtmlZip)
        {
            using var r = new StreamReader(archive.Entries.Single().Open());
            var text = r.ReadToEnd();
            Assert.Contains("Content-Type: image/webp", text);
            Assert.Contains("Content-Location: step-0001.webp", text);
            return;
        }
        var pictures = archive.Entries.Where(e => e.FullName.EndsWith(".webp", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, pictures.Count);
        Assert.All(pictures, e => Assert.True(e.CompressedLength >= e.Length, "packed pictures are not packed again"));
        var words = archive.Entries.Single(e => e.FullName.EndsWith(format is ExportFormat.HtmlZip ? ".html" : ".md", StringComparison.Ordinal));
        using var reader = new StreamReader(words.Open());
        Assert.Contains("screenshots/step-0001.webp", reader.ReadToEnd());
    }

    [Theory]
    [InlineData(ExportFormat.Docx, ".docx")]
    [InlineData(ExportFormat.Pdf, ".pdf")]
    [InlineData(ExportFormat.Project, ".ctrail")]
    public async Task What_cannot_show_webp_is_the_same_as_without_it(ExportFormat format, string ending)
    {
        var (store, session, _, _) = Session();
        var exporter = new RecordingExporter(store, null, new ImageResizer());
        async Task<long> Size(string name, bool webP) =>
            new FileInfo((await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, name + ending), format, WebP: webP))).OutputPath).Length;
        Assert.InRange(await Size("with", true) - await Size("without", false), -40, 40);
    }

    [Fact]
    public async Task A_width_limit_goes_with_webp_and_the_work_can_be_stopped()
    {
        var (store, session, _, _) = Session();
        var exporter = new RecordingExporter(store, null, new ImageResizer());
        var md = await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "small.md"), ExportFormat.Markdown, MaxImageWidth: 640, WebP: true));
        Assert.Equal((640, 400), ExportImages.Size(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(md.OutputPath)!, "screenshots", "step-0002.webp"))));

        using var stop = new CancellationTokenSource();
        var first = new Progress(() => stop.Cancel());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "stopped.md"), ExportFormat.Markdown, WebP: true), first, stop.Token));
        Assert.False(Directory.Exists(Path.Combine(_dir.Path, "stopped")));
    }

    private sealed class Progress(Action told) : IProgress<int> { public void Report(int value) => told(); }

    [Fact]
    public async Task A_picture_that_webp_cannot_hold_or_make_smaller_stays_as_it_is()
    {
        var (store, session, _, png) = Session();
        var md = await new RecordingExporter(store, null, new NoWebP()).ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "plain.md"), ExportFormat.Markdown, WebP: true));
        Assert.Equal(png, new FileInfo(Path.Combine(Path.GetDirectoryName(md.OutputPath)!, "screenshots", "step-0001.png")).Length);
        Assert.False(new ImageResizer().EncodeWebP(Path.Combine(_dir.Path, "missing.png"), 0, Path.Combine(_dir.Path, "x.webp"), default));
    }

    private sealed class NoWebP : IImageResizer
    {
        public bool Resize(string sourcePng, int maxWidth, string targetPng) => false;
        public bool EncodeWebP(string sourcePng, int maxWidth, string target, CancellationToken ct)
        {
            File.WriteAllBytes(target, new byte[new FileInfo(sourcePng).Length + 1]);
            return true;
        }
    }

    [Fact]
    public void The_setting_is_kept()
    {
        var file = Path.Combine(_dir.Path, "settings.json");
        Assert.Empty(new JsonFileSettingsService(file).TryUpdate(new RecorderSettings { WebPImages = true }));
        Assert.True(new JsonFileSettingsService(file).Current.WebPImages);
        Assert.False(new RecorderSettings().WebPImages);
    }
}
