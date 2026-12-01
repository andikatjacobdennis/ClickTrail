using System.Text;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>PDFs with text in any script: installed fonts are embedded (only the glyphs used) when needed.</summary>
public sealed class UnicodePdfTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private (FileRecordingStore, RecordingSession) Session(string title, string description)
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store" + Guid.NewGuid().ToString("N")[..6]));
        var session = new RecordingSession { Id = Guid.NewGuid(), StartedAt = SampleSessions.Start, Title = title };
        session.Steps.Add(new RecordedStep
        {
            Number = 1, Action = ActionKind.LeftClick, Description = description, DescriptionEdited = true,
            ScreenshotStatus = ScreenshotStatus.Disabled, Timestamp = SampleSessions.Start,
        });
        store.Create(session);
        store.Save(session);
        return (store, session);
    }

    [Fact]
    public void Western_european_guides_keep_the_standard_fonts()
    {
        var (_, s) = Session("Rapport annuel — Übersicht", "Cliquez sur « Enregistrer »");
        Assert.False(PdfDocumentWriter.NeedsUnicode(s));
        var (_, t) = Session("Отчёт", "Нажмите «Сохранить»");
        Assert.True(PdfDocumentWriter.NeedsUnicode(t));
    }

    [Fact]
    public async Task Other_scripts_are_embedded_and_print()
    {
        var (store, session) = Session("Отчёт · Αναφορά · 报告 · レポート · 보고서",
            "Нажмите «Сохранить» — Πατήστε Αποθήκευση — 点击保存 — 保存をクリック — 저장을 클릭");
        var fonts = new SystemPdfFonts();
        Assert.NotEmpty(fonts.Faces(0));
        var exporter = new RecordingExporter(store, fonts: fonts);
        var result = await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "Unicode.pdf"), ExportFormat.Pdf));
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(result.OutputPath));
        Assert.Contains("/Subtype /Type0", text);
        Assert.Contains("/Encoding /Identity-H", text);
        Assert.Contains("/ToUnicode", text);
        Assert.Contains("/FontFile2", text);
        Assert.True(new FileInfo(result.OutputPath).Length < 8 * 1024 * 1024, "only the glyphs used are embedded");

        // Render page 1 with the PDF support built into Windows: it must open, and show dark text on the page.
        var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(result.OutputPath);
        var pdf = await global::Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
        Assert.Equal(1u, pdf.PageCount);
        using var page = pdf.GetPage(0);
        using var output = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(output);
        output.Seek(0);
        using var png = System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(output);
        var bytes = new MemoryStream();
        await png.CopyToAsync(bytes);
        if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            await File.WriteAllBytesAsync(Path.Combine(dir, "unicode-pdf.png"), bytes.ToArray());
        }
        Assert.True(bytes.Length > 5000);

        // Without a font provider the same guide still saves (with "?" for the missing characters).
        var plain = await new RecordingExporter(store).ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "Plain.pdf"), ExportFormat.Pdf));
        Assert.DoesNotContain("/Type0", Encoding.Latin1.GetString(File.ReadAllBytes(plain.OutputPath)));
    }
}
