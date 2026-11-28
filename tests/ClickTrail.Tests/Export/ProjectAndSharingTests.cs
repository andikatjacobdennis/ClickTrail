using System.IO.Compression;
using System.Text;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.State;
using ClickTrail.Core.Storage;
using ClickTrail.Export;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Tests.Presentation;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>ClickTrail projects (save, reopen, hostile files), plain text, the clipboard format and recent files.</summary>
public sealed class ProjectAndSharingTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FileRecordingStore _store;
    private readonly RecordingSession _session;

    public ProjectAndSharingTests()
    {
        _store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        _session = SampleSessions.ThreeSteps();
        _session.Id = Guid.NewGuid();
        _session.Title = "Save a report";
        _session.Author = "Docs team";
        _session.Summary = "How to save\nthe weekly report.";
        _session.Steps[0].Comment = "Use the top menu.";
        _store.Create(_session);
        WritePng(1, 64, 40);
        WritePng(2, 80, 50);
        _store.Save(_session);
    }

    public void Dispose() => _dir.Dispose();

    private void WritePng(int step, int w, int h)
    {
        using var frame = CapturedFrame.Allocate(new PixelRect(0, 0, w, h));
        for (int i = 0; i < frame.Pixels.Length; i += 4) { frame.Pixels[i] = 30; frame.Pixels[i + 1] = 90; frame.Pixels[i + 2] = 200; frame.Pixels[i + 3] = 255; }
        using var s = _store.CreateScreenshot(_session.Id, step, out var rel);
        new WicPngEncoder().EncodePng(frame, s);
        _session.Steps[step - 1].ScreenshotFile = rel;
    }

    private async Task<string> SaveProject()
    {
        var path = Path.Combine(_dir.Path, "Guide.ctrail");
        var result = await new RecordingExporter(_store).ExportAsync(new ExportRequest(_session, path, ExportFormat.Project));
        return result.OutputPath;
    }

    private string MakeZip(Action<ZipArchive> fill)
    {
        var path = Path.Combine(_dir.Path, Guid.NewGuid().ToString("N") + ".ctrail");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create)) fill(zip);
        return path;
    }

    private static void AddText(ZipArchive zip, string name, string text)
    {
        using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
        w.Write(text);
    }

    [Fact]
    public async Task Project_round_trip_keeps_text_screenshots_and_details_as_a_new_saved_session()
    {
        var path = await SaveProject();
        var other = new FileRecordingStore(Path.Combine(_dir.Path, "other"));

        var opened = ProjectFile.Import(path, other);

        Assert.NotEqual(_session.Id, opened.Id);
        Assert.True(opened.IsSaved);
        Assert.Equal("Save a report", opened.Title);
        Assert.Equal("Docs team", opened.Author);
        Assert.Equal("How to save\nthe weekly report.", opened.Summary);
        Assert.Equal(_session.Steps.Count, opened.Steps.Count);
        for (int i = 0; i < opened.Steps.Count; i++)
        {
            Assert.Equal(_session.Steps[i].Description, opened.Steps[i].Description);
            Assert.Equal(_session.Steps[i].Action, opened.Steps[i].Action);
            Assert.Equal(i + 1, opened.Steps[i].Number);
        }
        Assert.Equal("Use the top menu.", opened.Steps[0].Comment);
        Assert.Equal("Ctrl+S", opened.Steps[2].KeyChord);
        for (int step = 1; step <= 2; step++)
        {
            var original = _store.ResolveScreenshot(_session.Id, _session.Steps[step - 1].ScreenshotFile)!;
            var copy = other.ResolveScreenshot(opened.Id, opened.Steps[step - 1].ScreenshotFile);
            Assert.NotNull(copy);
            Assert.Equal(File.ReadAllBytes(original), File.ReadAllBytes(copy!));
        }
        Assert.Equal(ScreenshotStatus.Expired, opened.Steps[2].ScreenshotStatus);

        // The imported session is a normal stored session: it loads again from the store.
        var reloaded = other.Load(opened.Id)!;
        Assert.Equal(opened.Steps.Count, reloaded.Steps.Count);
    }

    [Fact]
    public void A_project_with_a_path_escaping_screenshot_name_keeps_the_text_but_not_the_file()
    {
        var path = MakeZip(zip =>
        {
            AddText(zip, "../evil.png", "x");
            AddText(zip, "project.json", """
                {"format":"clicktrail.project","version":1,"session":{"startedAt":"2026-01-01T10:00:00+00:00",
                 "steps":[{"number":1,"action":"LeftClick","description":"Clicked\u0007 OK","screenshotFile":"../evil.png","screenshotStatus":"Captured"}]}}
                """);
        });
        var other = new FileRecordingStore(Path.Combine(_dir.Path, "other"));

        var opened = ProjectFile.Import(path, other);

        var step = Assert.Single(opened.Steps);
        Assert.Equal(ScreenshotStatus.Failed, step.ScreenshotStatus);
        Assert.Null(other.ResolveScreenshot(opened.Id, step.ScreenshotFile));
        Assert.DoesNotContain('\u0007', step.Description);
        Assert.False(File.Exists(Path.Combine(_dir.Path, "evil.png")));
    }

    [Theory]
    [InlineData("""{"format":"something.else","version":1,"session":{"steps":[]}}""")]
    [InlineData("""{"format":"clicktrail.project","version":99,"session":{"steps":[]}}""")]
    [InlineData("""{"format":"clicktrail.project","version":1}""")]
    public void Files_that_are_not_projects_or_are_too_new_are_refused(string json)
    {
        var path = MakeZip(zip => AddText(zip, "project.json", json));
        Assert.Throws<InvalidDataException>(() => ProjectFile.Import(path, _store));
    }

    [Fact]
    public void A_zip_without_a_project_description_or_a_damaged_file_is_refused()
    {
        var noJson = MakeZip(zip => AddText(zip, "readme.txt", "hello"));
        Assert.Throws<InvalidDataException>(() => ProjectFile.Import(noJson, _store));

        var garbage = Path.Combine(_dir.Path, "garbage.ctrail");
        File.WriteAllBytes(garbage, Encoding.ASCII.GetBytes("this is not a zip file at all"));
        Assert.ThrowsAny<InvalidDataException>(() => ProjectFile.Import(garbage, _store));

        var badJson = MakeZip(zip => AddText(zip, "project.json", "{ not json"));
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => ProjectFile.Import(badJson, _store));
    }

    [Fact]
    public void An_oversized_screenshot_is_skipped_not_copied()
    {
        var other = new FileRecordingStore(Path.Combine(_dir.Path, "other"));
        var path = MakeZip(zip =>
        {
            // One screenshot bigger than the limit: the step stays, the image does not.
            var entry = zip.CreateEntry("img/0001.png", CompressionLevel.Optimal);
            using (var s = entry.Open())
            {
                var chunk = new byte[1024 * 1024];
                for (int i = 0; i < 65; i++) s.Write(chunk);
            }
            AddText(zip, "project.json", """
                {"format":"clicktrail.project","version":1,"session":{"startedAt":"2026-01-01T10:00:00+00:00",
                 "steps":[{"number":1,"action":"LeftClick","description":"a","screenshotFile":"img/0001.png","screenshotStatus":"Captured"}]}}
                """);
        });

        var opened = ProjectFile.Import(path, other);  // the header says > 64 MB: skipped, not copied
        Assert.Equal(ScreenshotStatus.Failed, Assert.Single(opened.Steps).ScreenshotStatus);
    }

    [Fact]
    public void Plain_text_has_title_steps_comments_and_details_in_order()
    {
        var text = PlainTextDocumentWriter.Write(_session);
        Assert.StartsWith("Save a report", text);
        int s1 = text.IndexOf("1. ", StringComparison.Ordinal), s2 = text.IndexOf("2. ", StringComparison.Ordinal), s3 = text.IndexOf("3. ", StringComparison.Ordinal);
        Assert.True(s1 >= 0 && s1 < s2 && s2 < s3, text);
        Assert.Contains("Use the top menu.", text);
        Assert.Contains("The expected option is missing.", text);
        Assert.Contains("Ctrl+S", text);
        Assert.DoesNotContain("<", text);
    }

    [Fact]
    public async Task Text_and_project_exports_go_through_the_exporter()
    {
        var exporter = new RecordingExporter(_store);
        var txt = await exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_dir.Path, "Guide.txt"), ExportFormat.Text));
        var bytes = File.ReadAllBytes(txt.OutputPath);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        Assert.Contains("Save a report", Encoding.UTF8.GetString(bytes));

        var project = await SaveProject();
        using var zip = ZipFile.OpenRead(project);
        Assert.NotNull(zip.GetEntry("project.json"));
        Assert.Equal(2, zip.Entries.Count(e => e.FullName.StartsWith("img/", StringComparison.Ordinal)));
        Assert.DoesNotContain(Directory.GetFiles(_dir.Path), f => f.Contains(".partial-", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("<p>plain</p>")]
    [InlineData("<html><head><title>t</title></head><body class=\"x\"><h1>Ünïcödé “quotes” 日本</h1></body></html>")]
    public void Clipboard_html_offsets_point_at_the_right_bytes(string html)
    {
        var wrapped = ClipboardHtml.Wrap(html);
        var bytes = Encoding.UTF8.GetBytes(wrapped);
        int Value(string key)
        {
            int i = wrapped.IndexOf(key + ":", StringComparison.Ordinal) + key.Length + 1;
            return int.Parse(wrapped.AsSpan(i, 10), System.Globalization.CultureInfo.InvariantCulture);
        }
        int startHtml = Value("StartHTML"), endHtml = Value("EndHTML"), startFrag = Value("StartFragment"), endFrag = Value("EndFragment");
        Assert.Equal(bytes.Length, endHtml);
        Assert.StartsWith("<html", Encoding.UTF8.GetString(bytes, startHtml, 5));
        Assert.EndsWith("<!--StartFragment-->", Encoding.UTF8.GetString(bytes, 0, startFrag));
        Assert.StartsWith("<!--EndFragment-->", Encoding.UTF8.GetString(bytes, endFrag, bytes.Length - endFrag));
        var fragment = Encoding.UTF8.GetString(bytes, startFrag, endFrag - startFrag);
        Assert.Contains(html.Contains("<body", StringComparison.Ordinal) ? "<h1>Ünïcödé “quotes” 日本</h1>" : "<p>plain</p>", fragment);
    }

    [Fact]
    public void Recent_files_are_newest_first_unique_capped_and_survive_a_damaged_file()
    {
        var path = Path.Combine(_dir.Path, "recent.json");
        var recent = new RecentFiles(path);
        for (int i = 0; i < 12; i++) recent.Add(Path.Combine(_dir.Path, $"f{i}.md"));
        recent.Add(Path.Combine(_dir.Path, "F3.md"));
        Assert.Equal(RecentFiles.Capacity, recent.Items.Count);
        Assert.Equal(Path.Combine(_dir.Path, "F3.md"), recent.Items[0]);
        Assert.Single(recent.Items, i => i.EndsWith("f3.md", StringComparison.OrdinalIgnoreCase));

        var again = new RecentFiles(path);
        Assert.Equal(recent.Items, again.Items);

        File.WriteAllText(path, "[ broken");
        Assert.Empty(new RecentFiles(path).Items);
        File.WriteAllText(path, """["relative\\path.md", "", null]""");
        Assert.Empty(new RecentFiles(path).Items);
    }
}

/// <summary>Opening projects, copying and the saved-file buttons, through the main view model.</summary>
public sealed class SharingViewModelTests : IDisposable
{
    private sealed class FakeClipboard : IClipboardService
    {
        public List<(string Html, string Text)> Guides { get; } = new();
        public List<(BitmapSource? Image, string Html, string Text)> Steps { get; } = new();
        public bool Succeed = true;
        public bool SetGuide(string html, string text) { Guides.Add((html, text)); return Succeed; }
        public bool SetStep(BitmapSource? image, string html, string text) { Steps.Add((image, html, text)); return Succeed; }
    }

    private readonly TempDir _dir = new();
    private readonly FakeRecordingService _rec = new();
    private readonly FakeExporter _exporter = new();
    private readonly FakeMessages _messages = new();
    private readonly FakeFiles _files = new();
    private readonly NullShell _shell = new();
    private readonly FakeClipboard _clipboard = new();
    private readonly FileRecordingStore _store;
    private readonly RecentFiles _recent;
    private readonly RecorderViewModel _vm;

    public SharingViewModelTests()
    {
        _store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        _recent = new RecentFiles(Path.Combine(_dir.Path, "recent.json"));
        _vm = new RecorderViewModel(_rec, new InMemorySettingsService(), _exporter, _store, new FakeCapture(), new FakeCommentUi(), _messages,
            _files, new FakeDialogs(), _shell, new FakeClock(), new FakeOverlay(), new FakeEditor(), clipboard: _clipboard, recent: _recent);
    }

    public void Dispose() => _dir.Dispose();

    private async Task<string> MakeProject()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "src"));
        var session = SampleSessions.ThreeSteps();
        session.Id = Guid.NewGuid();
        store.Create(session);
        foreach (var s in session.Steps) { s.ScreenshotFile = null; if (s.ScreenshotStatus == ScreenshotStatus.Captured) s.ScreenshotStatus = ScreenshotStatus.Disabled; }
        store.Save(session);
        var path = Path.Combine(_dir.Path, "Guide.ctrail");
        await new RecordingExporter(store).ExportAsync(new ExportRequest(session, path, ExportFormat.Project));
        return path;
    }

    [Fact]
    public async Task Opening_a_project_goes_to_review_and_remembers_the_file()
    {
        var path = await MakeProject();
        Assert.True(_vm.OpenProjectCommand.CanExecute());

        Assert.True(await _vm.OpenProjectAsync(path));

        Assert.Equal(RecorderState.Review, _vm.State);
        Assert.NotNull(_rec.Reviewed);
        Assert.Equal(3, _vm.ReviewItems.Count(i => i is StepViewModel));
        Assert.Equal(path, _vm.LastSavedPath);
        Assert.True(_vm.HasSavedFile);
        Assert.Equal(path, Assert.Single(_vm.RecentFiles));
        Assert.True(_vm.HasRecentFiles);

        _vm.OpenSavedCommand.Execute();
        _vm.ShowSavedInFolderCommand.Execute();
        Assert.Equal(path, Assert.Single(_shell.Opened));
        Assert.Equal(path, Assert.Single(_shell.Revealed));
    }

    [Fact]
    public async Task A_missing_recent_file_is_reported_and_dropped_from_the_list()
    {
        var gone = Path.Combine(_dir.Path, "gone.ctrail");
        _recent.Add(gone);
        Assert.Single(_vm.RecentFiles);

        Assert.False(await _vm.OpenProjectAsync(gone));

        Assert.Equal(RecorderState.Idle, _vm.State);
        Assert.Single(_messages.Errors);
        Assert.Empty(_vm.RecentFiles);
    }

    [Fact]
    public async Task A_damaged_project_shows_an_error_and_stays_idle()
    {
        var bad = Path.Combine(_dir.Path, "bad.ctrail");
        File.WriteAllText(bad, "not a project");

        Assert.False(await _vm.OpenProjectAsync(bad));

        Assert.Equal(RecorderState.Idle, _vm.State);
        Assert.Contains("could not be opened", Assert.Single(_messages.Errors));
        Assert.False(_vm.IsBusy);
    }

    [Fact]
    public async Task Browse_uses_the_open_dialog_and_cancel_does_nothing()
    {
        _files.OpenPath = null;
        _vm.OpenProjectCommand.Execute();
        Assert.Equal(RecorderState.Idle, _vm.State);

        _files.OpenPath = await MakeProject();
        _vm.OpenProjectCommand.Execute();
        for (int i = 0; i < 200 && _vm.State != RecorderState.Review; i++) await Task.Delay(20);
        Assert.Equal(RecorderState.Review, _vm.State);
    }

    [Fact]
    public async Task Saving_records_the_file_for_Open_and_Show_in_folder()
    {
        await _vm.StartAsync();
        await _vm.StopAsync();
        Assert.False(_vm.HasSavedFile);
        Assert.False(_vm.OpenSavedCommand.CanExecute());

        await _vm.SaveAsync();

        Assert.Equal("C:\\out\\Rec.md", _vm.LastSavedPath);
        Assert.True(_vm.OpenSavedCommand.CanExecute());
        Assert.Equal("C:\\out\\Rec.md", _vm.RecentFiles[0]);
    }

    [Fact]
    public async Task Copy_puts_the_guide_and_single_steps_on_the_clipboard()
    {
        Assert.False(_vm.CopyGuideCommand.CanExecute());
        await _vm.StartAsync();
        await _vm.StopAsync();
        Assert.True(_vm.CopyGuideCommand.CanExecute());

        Assert.True(_vm.CopyGuide());
        var (html, text) = Assert.Single(_clipboard.Guides);
        Assert.Contains("User left-clicked", html);
        Assert.Contains("User left-clicked", text);

        var step = _vm.ReviewItems.OfType<StepViewModel>().First();
        Assert.True(_vm.CopyStepCommand.CanExecute(step));
        _vm.CopyStepCommand.Execute(step);
        var copied = Assert.Single(_clipboard.Steps);
        Assert.StartsWith("1. ", copied.Text);
        Assert.Null(copied.Image);  // the fake step has no screenshot

        _clipboard.Succeed = false;
        Assert.False(_vm.CopyGuide());
        Assert.Contains("clipboard", Assert.Single(_messages.Errors));
    }
}
