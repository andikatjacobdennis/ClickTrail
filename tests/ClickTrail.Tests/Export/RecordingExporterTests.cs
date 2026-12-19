using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using MimeKit;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Export;
using Xunit;

namespace ClickTrail.Tests.Export;

public sealed class RecordingExporterTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FileRecordingStore _store;
    private readonly RecordingSession _session;
    private readonly RecordingExporter _exporter;
    private readonly string _out;

    public RecordingExporterTests()
    {
        _store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        _session = SampleSessions.ThreeSteps();
        _session.Id = Guid.NewGuid();
        _store.Create(_session);
        WriteImage(1, 0x11);
        WriteImage(2, 0x22);
        _store.Save(_session);
        _exporter = new RecordingExporter(_store);
        _out = Path.Combine(_dir.Path, "out with spaces Ü");
        Directory.CreateDirectory(_out);
    }

    public void Dispose() => _dir.Dispose();

    private void WriteImage(int step, byte fill)
    {
        using var s = _store.CreateScreenshot(_session.Id, step, out var rel);
        var bytes = new byte[256];
        Array.Fill(bytes, fill);
        s.Write(bytes);
        _session.Steps[step - 1].ScreenshotFile = rel;
    }

    private static IEnumerable<string> LinkTargets(string md) =>
        Regex.Matches(md, @"\]\(([^)]*)\)").Select(m => m.Groups[1].Value).Distinct();

    private string[] StagingLeftovers() =>
        Directory.GetFileSystemEntries(_out).Where(p => Path.GetFileName(p).Contains(".partial-")).ToArray();

    [Fact]
    public async Task Markdown_export_creates_the_portable_folder_structure()
    {
        var result = await _exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_out, "My Recording.md"), ExportFormat.Markdown));

        var folder = Path.Combine(_out, "My Recording");
        Assert.Equal(Path.Combine(folder, "My Recording.md"), result.OutputPath);
        Assert.True(File.Exists(Path.Combine(folder, "screenshots", "step-0001.png")));
        Assert.True(File.Exists(Path.Combine(folder, "screenshots", "step-0002.png")));
        Assert.False(File.Exists(Path.Combine(folder, "screenshots", "step-0003.png")));
        Assert.Equal(2, result.ScreenshotsWritten);
        Assert.Equal(1, result.StepsWithoutScreenshot);
        Assert.Empty(StagingLeftovers());

        var bytes = await File.ReadAllBytesAsync(result.OutputPath);
        Assert.False(bytes.Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }), "UTF-8 without BOM expected");
        var md = Encoding.UTF8.GetString(bytes);
        Assert.Contains("Click “File”", md);
        foreach (var target in LinkTargets(md))
            Assert.True(File.Exists(Path.Combine(folder, target.Replace('/', Path.DirectorySeparatorChar))), $"Broken link {target}");
    }

    [Fact]
    public async Task Exported_folder_still_works_after_being_moved()
    {
        var result = await _exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_out, "Movable.md"), ExportFormat.Markdown));
        var moved = Path.Combine(_dir.Path, "elsewhere", "deeper", "Movable");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        Directory.Move(Path.GetDirectoryName(result.OutputPath)!, moved);

        var md = await File.ReadAllTextAsync(Path.Combine(moved, "Movable.md"));
        Assert.DoesNotContain(_out, md);
        Assert.DoesNotContain(_dir.Path, md);
        foreach (var target in LinkTargets(md))
            Assert.True(File.Exists(Path.Combine(moved, target)), $"Broken link after move: {target}");
    }

    [Fact]
    public async Task Same_recording_exports_identically()
    {
        var a = await _exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_out, "A.md"), ExportFormat.Markdown));
        var b = await _exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_out, "B.md"), ExportFormat.Markdown));
        Assert.Equal(await File.ReadAllBytesAsync(a.OutputPath), await File.ReadAllBytesAsync(b.OutputPath));
        Assert.Equal(
            await File.ReadAllBytesAsync(Path.Combine(_out, "A", "screenshots", "step-0001.png")),
            await File.ReadAllBytesAsync(Path.Combine(_out, "B", "screenshots", "step-0001.png")));
    }

    [Fact]
    public async Task Existing_folder_is_never_overwritten()
    {
        var existing = Path.Combine(_out, "Taken");
        Directory.CreateDirectory(existing);
        await File.WriteAllTextAsync(Path.Combine(existing, "keep.txt"), "user data");

        var ex = await Assert.ThrowsAsync<ExportException>(() =>
            _exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_out, "Taken.md"), ExportFormat.Markdown)));
        Assert.Equal(ExportError.DestinationExists, ex.Error);
        Assert.Equal("user data", await File.ReadAllTextAsync(Path.Combine(existing, "keep.txt")));
        Assert.Single(Directory.GetFileSystemEntries(existing));
    }

    [Fact]
    public async Task Cancellation_leaves_nothing_behind_and_keeps_session_assets()
    {
        using var cts = new CancellationTokenSource();
        _exporter.BeforeCommit = _ => cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_out, "Cancelled.md"), ExportFormat.Markdown), null, cts.Token));
        Assert.False(Directory.Exists(Path.Combine(_out, "Cancelled")));
        Assert.Empty(StagingLeftovers());
        Assert.NotNull(_store.ResolveScreenshot(_session.Id, _session.Steps[0].ScreenshotFile));
    }

    [Fact]
    public async Task Already_cancelled_token_does_nothing()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_out, "Never.md"), ExportFormat.Markdown), null, cts.Token));
        Assert.Empty(Directory.GetFileSystemEntries(_out));
    }

    [Fact]
    public async Task Write_failure_is_reported_and_cleaned_up_so_a_retry_succeeds()
    {
        _exporter.BeforeCommit = _ => throw new IOException("There is not enough space on the disk.", unchecked((int)0x80070070));
        var ex = await Assert.ThrowsAsync<ExportException>(() =>
            _exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_out, "Retry.md"), ExportFormat.Markdown)));
        Assert.Equal(ExportError.DiskFull, ex.Error);
        Assert.False(Directory.Exists(Path.Combine(_out, "Retry")));
        Assert.Empty(StagingLeftovers());

        _exporter.BeforeCommit = null;
        var result = await _exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_out, "Retry.md"), ExportFormat.Markdown));
        Assert.True(File.Exists(result.OutputPath));
    }

    [Fact]
    public async Task Unavailable_folder_is_reported()
    {
        var ex = await Assert.ThrowsAsync<ExportException>(() =>
            _exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_out, "missing", "x.md"), ExportFormat.Markdown)));
        Assert.Equal(ExportError.FolderUnavailable, ex.Error);
    }

    [Fact]
    public async Task Screenshot_missing_from_store_is_explained_not_linked()
    {
        File.Delete(_store.ResolveScreenshot(_session.Id, _session.Steps[1].ScreenshotFile)!);
        var result = await _exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_out, "Partial.md"), ExportFormat.Markdown));
        var md = await File.ReadAllTextAsync(result.OutputPath);
        Assert.DoesNotContain("step-0002.png", md);
        Assert.Contains("missing from the recorder's session store", md);
        Assert.Equal(1, result.ScreenshotsWritten);
    }

    [Fact]
    public async Task Hostile_captured_text_cannot_inject_markup_or_paths()
    {
        _session.Steps[0].TargetName = "](http://evil)<img src=x onerror=alert(1)>";
        _session.Steps[0].WindowTitle = "..\\..\\Windows";
        _session.Steps[0].Description = "User left-clicked “](http://evil)” in x";
        var result = await _exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_out, "Safe.md"), ExportFormat.Markdown));
        var md = await File.ReadAllTextAsync(result.OutputPath);
        Assert.DoesNotMatch(new Regex("(?<!\\\\)<img"), md); // only the escaped, literal form may appear
        Assert.Contains("\\](http://evil)", md);
        Assert.All(LinkTargets(md.Replace("\\]", "")), t => Assert.StartsWith("screenshots/", t));
    }

    [Fact]
    public async Task Markdown_zip_preserves_relative_paths()
    {
        var path = Path.Combine(_out, "Packed.zip");
        await _exporter.ExportAsync(new ExportRequest(_session, path, ExportFormat.MarkdownZip));
        using var zip = ZipFile.OpenRead(path);
        // The same files as a Markdown folder: the steps as data are next to the Markdown in every Markdown save.
        Assert.Equal(new[] { "Packed/Packed.md", "Packed/Packed.steps.json", "Packed/screenshots/step-0001.png", "Packed/screenshots/step-0002.png" },
            zip.Entries.Select(e => e.FullName).OrderBy(n => n, StringComparer.Ordinal));
        using var reader = new StreamReader(zip.GetEntry("Packed/Packed.md")!.Open());
        var md = await reader.ReadToEndAsync();
        foreach (var target in LinkTargets(md)) Assert.NotNull(zip.GetEntry("Packed/" + target));
    }

    [Fact]
    public async Task Existing_zip_requires_confirmation()
    {
        var path = Path.Combine(_out, "Exists.zip");
        await File.WriteAllTextAsync(path, "old");
        var ex = await Assert.ThrowsAsync<ExportException>(() => _exporter.ExportAsync(new ExportRequest(_session, path, ExportFormat.MhtmlZip)));
        Assert.Equal(ExportError.DestinationExists, ex.Error);
        Assert.Equal("old", await File.ReadAllTextAsync(path));

        await _exporter.ExportAsync(new ExportRequest(_session, path, ExportFormat.MhtmlZip, OverwriteConfirmed: true));
        using var zip = ZipFile.OpenRead(path);
        Assert.Equal("Exists.mht", Assert.Single(zip.Entries).FullName);
        Assert.Empty(StagingLeftovers());
    }

    [Fact]
    public async Task Legacy_zip_contains_a_valid_mhtml_document()
    {
        _session.Steps[0].Description = "User left-clicked “<b>File</b>” & more";
        var path = Path.Combine(_out, "Legacy.zip");
        await _exporter.ExportAsync(new ExportRequest(_session, path, ExportFormat.MhtmlZip));
        using var zip = ZipFile.OpenRead(path);
        var entry = Assert.Single(zip.Entries);
        Assert.Equal("Legacy.mht", entry.FullName);

        using var ms = new MemoryStream();
        using (var es = entry.Open()) await es.CopyToAsync(ms);
        ms.Position = 0;
        var message = await MimeMessage.LoadAsync(ms);
        var related = Assert.IsType<MultipartRelated>(message.Body);
        var html = Assert.IsType<TextPart>(related.Root);
        Assert.Equal("text/html", html.ContentType.MimeType);
        var images = related.OfType<MimePart>().Where(p => p.ContentType.MimeType == "image/png").ToList();
        Assert.Equal(2, images.Count);
        foreach (var img in images) Assert.Contains("cid:" + img.ContentId, html.Text);
        Assert.Contains("&lt;b&gt;File&lt;/b&gt;", html.Text);
        Assert.DoesNotContain("<b>File</b>", html.Text);
        using var decoded = new MemoryStream();
        images[0].Content!.DecodeTo(decoded);
        Assert.Equal(256, decoded.Length);
    }

    [Fact]
    public void Io_errors_are_translated_into_user_messages()
    {
        Assert.Equal(ExportError.DiskFull, RecordingExporter.Translate(new IOException("x", unchecked((int)0x80070070))).Error);
        Assert.Equal(ExportError.AccessDenied, RecordingExporter.Translate(new UnauthorizedAccessException()).Error);
        Assert.Equal(ExportError.FolderUnavailable, RecordingExporter.Translate(new DirectoryNotFoundException()).Error);
    }
}
