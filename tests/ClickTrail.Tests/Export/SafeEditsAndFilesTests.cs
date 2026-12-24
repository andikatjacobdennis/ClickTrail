using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Privacy;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Tests.Presentation;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>A store whose saves can be made to fail, and that counts them.</summary>
internal sealed class FlakyStore(IRecordingStore inner) : IRecordingStore
{
    public bool FailSaves;
    public int Saves;
    public void Create(RecordingSession session) => inner.Create(session);
    public void Save(RecordingSession session)
    {
        if (FailSaves) throw new IOException("The disk is full.");
        Saves++;
        inner.Save(session);
    }
    public void AppendStep(Guid sessionId, RecordedStep step) => inner.AppendStep(sessionId, step);
    public void AppendExpired(Guid sessionId, int stepNumber) => inner.AppendExpired(sessionId, stepNumber);
    public RecordingSession? Load(Guid sessionId) => inner.Load(sessionId);
    public IReadOnlyList<Guid> ListSessions() => inner.ListSessions();
    public IDisposable AcquireLock(Guid sessionId) => inner.AcquireLock(sessionId);
    public bool IsLocked(Guid sessionId) => inner.IsLocked(sessionId);
    public Stream CreateScreenshot(Guid sessionId, int stepNumber, out string relativeName) => inner.CreateScreenshot(sessionId, stepNumber, out relativeName);
    public string? ResolveScreenshot(Guid sessionId, string? relativeName) => inner.ResolveScreenshot(sessionId, relativeName);
    public void DeleteScreenshot(Guid sessionId, string relativeName) => inner.DeleteScreenshot(sessionId, relativeName);
    public void ReplaceScreenshot(Guid sessionId, string relativeName, Action<Stream> write) => inner.ReplaceScreenshot(sessionId, relativeName, write);
    public string? FolderOf(Guid sessionId) => inner.FolderOf(sessionId);
    public void Delete(Guid sessionId) => inner.Delete(sessionId);
}

/// <summary>Review edits: undo keeps what describes an edited picture, and an edit that cannot be saved is taken back.</summary>
public sealed class SafeReviewEditTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly RecordingSession _s = new() { StartedAt = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero), IsSaved = true };

    public SafeReviewEditTests()
    {
        for (int n = 1; n <= 3; n++)
            _s.Steps.Add(new RecordedStep
            {
                Number = n, Description = "step " + n, Action = ActionKind.LeftClick, Timestamp = _s.StartedAt.AddSeconds(n),
                ScreenshotFile = $"step-{n}.png", ScreenshotStatus = ScreenshotStatus.Captured, ScreenshotBounds = new PixelRect(0, 0, 800, 600),
            });
    }

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Undoing_a_text_edit_keeps_what_describes_a_picture_edited_since()
    {
        var editor = new ReviewEditor();
        Assert.True(editor.EditDescription(_s, 2, "Open the settings"));
        // Then the picture is cut and an area hidden (image edits have their own way back).
        _s.Steps[1].ScreenshotBounds = new PixelRect(100, 50, 300, 200);
        _s.Steps[1].RedactedAreas = 1;

        Assert.True(editor.Undo(_s));
        Assert.Equal("step 2", _s.Steps[1].Description);
        Assert.Equal(new PixelRect(100, 50, 300, 200), _s.Steps[1].ScreenshotBounds);   // matches the picture as it is
        Assert.Equal(1, _s.Steps[1].RedactedAreas);

        Assert.True(editor.Redo(_s));
        Assert.Equal("Open the settings", _s.Steps[1].Description);
        Assert.Equal(new PixelRect(100, 50, 300, 200), _s.Steps[1].ScreenshotBounds);
    }

    [Fact]
    public void An_edit_that_cannot_be_saved_is_taken_back_and_undo_stays_as_it_was()
    {
        var store = new FlakyStore(new FileRecordingStore(_dir.Path));
        store.Create(_s);
        var editor = new ReviewEditor(store);

        store.FailSaves = true;
        Assert.Throws<IOException>(() => editor.EditDescription(_s, 1, "Changed"));
        Assert.Equal("step 1", _s.Steps[0].Description);   // what is shown is what is saved
        Assert.True(_s.IsSaved);
        Assert.False(editor.CanUndo(_s));                   // nothing to undo: the edit did not happen
        Assert.Throws<IOException>(() => editor.MoveStep(_s, 1, 3));
        Assert.Equal(new[] { "step 1", "step 2", "step 3" }, _s.Steps.Select(x => x.Description));
        Assert.Equal(0, editor.ReplaceText(_s, t => t));

        store.FailSaves = false;
        Assert.True(editor.EditDescription(_s, 1, "Changed"));
        store.FailSaves = true;
        Assert.Throws<IOException>(() => editor.Undo(_s));
        Assert.Equal("Changed", _s.Steps[0].Description);   // the undo did not happen either
        Assert.True(editor.CanUndo(_s));
        Assert.False(editor.CanRedo(_s));

        store.FailSaves = false;
        Assert.True(editor.Undo(_s));
        Assert.Equal("step 1", _s.Steps[0].Description);
        Assert.Equal("step 1", store.Load(_s.Id)!.Steps[0].Description);
    }

    [Fact]
    public void Text_replaced_everywhere_is_taken_back_when_it_cannot_be_saved()
    {
        var store = new FlakyStore(new FileRecordingStore(_dir.Path));
        store.Create(_s);
        var editor = new ReviewEditor(store);
        store.FailSaves = true;
        Assert.Throws<IOException>(() => editor.ReplaceText(_s, t => t?.Replace("step", "stage")));
        Assert.Equal(new[] { "step 1", "step 2", "step 3" }, _s.Steps.Select(x => x.Description));
        Assert.False(editor.CanUndo(_s));
    }

    [Fact]
    public void Pictures_put_in_while_importing_are_saved_once_at_the_end_not_once_each()
    {
        var store = new FlakyStore(new FileRecordingStore(_dir.Path));
        var session = new RecordingSession { StartedAt = DateTimeOffset.Now };
        for (int n = 1; n <= 5; n++) session.Steps.Add(new RecordedStep { Number = n, Action = ActionKind.LeftClick, ScreenshotStatus = ScreenshotStatus.Failed });
        store.Create(session);
        var png = new WicPngEncoder();
        var editor = new SessionEditor(store, png, png);
        for (int n = 1; n <= 5; n++)
        {
            using var frame = FakeCapture.NewFrame();
            Assert.True(editor.PutScreenshot(session, n, frame));
        }
        Assert.Equal(0, store.Saves);
        Assert.All(session.Steps, s => Assert.True(File.Exists(store.ResolveScreenshot(session.Id, s.ScreenshotFile))));
        Assert.False(editor.CanRevertImage(session, 1));   // nothing to go back to: these are the first pictures

        using (var again = FakeCapture.NewFrame()) Assert.True(editor.ReplaceScreenshot(session, 1, again));
        Assert.Equal(1, store.Saves);                       // an edit by the user is still saved at once
        Assert.True(editor.CanRevertImage(session, 1));
    }
}

/// <summary>Comparing two versions of a long guide is quick.</summary>
public sealed class GuideCompareSpeedTests
{
    [Fact]
    public void Two_long_guides_that_mostly_agree_are_compared_quickly()
    {
        RecordingSession Guide(Func<int, string> name)
        {
            var s = new RecordingSession();
            for (int i = 0; i < 3000; i++)
                s.Steps.Add(new RecordedStep { Number = i + 1, Action = ActionKind.LeftClick, TargetName = name(i), ApplicationName = "Editor" });
            return s;
        }
        var before = Guide(i => "Button " + i);
        var after = Guide(i => i == 1500 ? "Something new" : "Button " + i);
        var clock = Stopwatch.StartNew();
        var changes = GuideCompare.Compare(before, after);
        clock.Stop();
        Assert.Equal(2999, changes.Count(c => c.Kind == GuideCompare.ChangeKind.Same));
        Assert.Contains(changes, c => c.After?.TargetName == "Something new");
        Assert.True(clock.ElapsedMilliseconds < 1500, $"Comparing took {clock.ElapsedMilliseconds} ms.");
    }
}

/// <summary>Reading a click's name from the screen reads only the strip around the pointer.</summary>
public sealed class ScreenNameStripTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private sealed class AreaOcr : ITextRecognizer
    {
        public bool IsAvailable => true;
        public int Whole, Areas;
        public PixelRect? Asked;
        public Task<IReadOnlyList<OcrLine>> RecognizeAsync(string imagePath, CancellationToken cancellationToken = default)
        {
            Whole++;
            return Task.FromResult<IReadOnlyList<OcrLine>>(Array.Empty<OcrLine>());
        }
        public Task<IReadOnlyList<OcrLine>> RecognizeAsync(string imagePath, PixelRect area, CancellationToken cancellationToken = default)
        {
            Areas++;
            Asked = area;
            IReadOnlyList<OcrLine> lines = new[] { new OcrLine(new[] { new OcrWord("Submit", new PixelRect(12, 14, 30, 14)) }) };
            return Task.FromResult(lines);
        }
    }

    private sealed class NoName : IUiElementInspectionService
    {
        public Task<UiElementInfo> InspectAtAsync(PixelPoint point, CancellationToken cancellationToken = default) =>
            Task.FromResult(new UiElementInfo(null, "pane", null, null));
    }

    [Fact]
    public async Task Only_the_strip_around_the_pointer_is_read()
    {
        var input = new FakeInputService();
        var ocr = new AreaOcr();
        var service = new RecordingService(input, new FakeWindows(), new NoName(), new FakeCapture(), new WicPngEncoder(),
            new FileRecordingStore(_dir.Path), new InMemorySettingsService(), new FakeClock(), textRecognizer: ocr);
        var step = new SemaphoreSlim(0);
        service.StepRecorded += (_, _) => step.Release();
        try
        {
            await service.StartAsync();
            input.Current.LeftClick(x: 20, y: 20);
            Assert.True(await step.WaitAsync(TimeSpan.FromSeconds(10)));
            var session = await service.StopAsync();
            Assert.Equal("Submit", Assert.Single(session.Steps).TargetName);
            Assert.Equal((0, 1), (ocr.Whole, ocr.Areas));
            Assert.Equal(new PixelRect(20 - RecordingService.NameStripWidth / 2, 20 - RecordingService.NameStripHeight / 2,
                RecordingService.NameStripWidth, RecordingService.NameStripHeight), ocr.Asked);
        }
        finally
        {
            await service.ShutdownAsync();
        }
    }
}

/// <summary>Screenshots taken apart from a click keep only what is being recorded.</summary>
public sealed class ScopeOfOtherScreenshotsTests : IDisposable
{
    private readonly FakeInputService _input = new();
    private readonly FakeWindows _windows = new();
    private readonly FakeCapture _capture = new();
    private readonly TempDir _dir = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly RecordingService _service;
    private readonly SemaphoreSlim _steps = new(0);

    public ScopeOfOtherScreenshotsTests()
    {
        _service = new RecordingService(_input, _windows, new FakeInspector(), _capture, new FakeEncoder(), new FileRecordingStore(_dir.Path), _settings, new FakeClock());
        _service.StepRecorded += (_, _) => _steps.Release();
    }

    public void Dispose()
    {
        _service.ShutdownAsync().Wait(5000);
        _dir.Dispose();
    }

    private void Use(RecordingOptions o) => Assert.Empty(_settings.TryUpdate(new RecorderSettings { Recording = o }));

    [Fact]
    public async Task A_comment_screenshot_is_cut_to_the_recorded_area()
    {
        Use(new RecordingOptions { Scope = RecordScope.Region, ScopeRegion = new PixelRect(0, 0, 40, 40) });
        await _service.StartAsync();
        await _service.AddCommentAsync(new CommentInput("Look here", null, FakeCapture.NewFrame(), null, 0));
        Assert.True(await _steps.WaitAsync(TimeSpan.FromSeconds(10)));
        var session = await _service.StopAsync();
        var step = Assert.Single(session.Steps);
        Assert.True(step.HasScreenshot);
        Assert.Equal(new PixelRect(0, 0, 40, 40), step.ScreenshotBounds);
    }

    [Fact]
    public async Task A_comment_screenshot_with_nothing_of_the_recorded_program_is_not_kept()
    {
        Use(new RecordingOptions { Scope = RecordScope.OneApp, ScopeApp = "editor" });
        _windows.Visible.Add(new VisibleWindow(new PixelRect(0, 0, 30, 30), "mail.exe"));   // another program only
        await _service.StartAsync();
        await _service.AddCommentAsync(new CommentInput("Look here", null, FakeCapture.NewFrame(), null, 0));
        Assert.True(await _steps.WaitAsync(TimeSpan.FromSeconds(10)));
        var session = await _service.StopAsync();
        var step = Assert.Single(session.Steps);
        Assert.False(step.HasScreenshot);
        Assert.Contains("nothing of what is being recorded", step.ScreenshotNote);
    }

    [Fact]
    public async Task A_click_screenshot_of_another_screen_is_not_kept()
    {
        Use(new RecordingOptions { Scope = RecordScope.Region, ScopeRegion = new PixelRect(0, 0, 40, 40) });
        _capture.Handler = _ => new CaptureResult(FakeCapture.NewFrame(new PixelRect(500, 0, 64, 48)), null);
        await _service.StartAsync();
        _input.Current.RightClick(x: 20, y: 20);
        Assert.True(await _steps.WaitAsync(TimeSpan.FromSeconds(10)));
        var session = await _service.StopAsync();
        var step = Assert.Single(session.Steps);
        Assert.False(step.HasScreenshot);
        Assert.Equal(ScreenshotStatus.Failed, step.ScreenshotStatus);
    }

    [Fact]
    public void Cropping_to_an_area_off_the_frame_keeps_nothing()
    {
        using var frame = FakeCapture.NewFrame();
        Assert.Null(RecordingScope.Crop(frame, new PixelRect(100, 100, 10, 10)));
        Assert.Same(frame, RecordingScope.Crop(frame, new PixelRect(-5, -5, 100, 100)));
    }
}

/// <summary>Settings and rules: read-only readers, files in use, earlier bad copies and the user's own choices.</summary>
public sealed class SettingsFilesTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Settings_in_use_by_another_program_are_not_moved_aside()
    {
        var path = Path.Combine(_dir.Path, "settings.json");
        new JsonFileSettingsService(path).TryUpdate(new RecorderSettings { RecentScreenCaptureCount = 7 });
        // Another program has it open, allowing it to be renamed but not read (as some backup and scanning tools do).
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Delete))
        {
            var s = JsonFileSettingsService.Load(path, out var problem);
            Assert.NotNull(problem);
            Assert.Equal(new RecorderSettings().RecentScreenCaptureCount, s.RecentScreenCaptureCount);
        }
        Assert.False(File.Exists(path + ".bad"));
        Assert.Equal(7, new JsonFileSettingsService(path).Current.RecentScreenCaptureCount);   // still there, still the user's
    }

    [Fact]
    public void A_reader_that_only_reads_never_moves_or_writes_the_file()
    {
        var path = Path.Combine(_dir.Path, "settings.json");
        File.WriteAllText(path, "{ not json");
        var reader = new JsonFileSettingsService(path, readOnly: true);
        Assert.Equal(new RecorderSettings().RecentScreenCaptureCount, reader.Current.RecentScreenCaptureCount);
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".bad"));
        Assert.NotEmpty(reader.TryUpdate(new RecorderSettings()));
        Assert.Equal("{ not json", File.ReadAllText(path));
    }

    [Fact]
    public void A_second_bad_settings_file_keeps_the_first_bad_copy()
    {
        var path = Path.Combine(_dir.Path, "settings.json");
        File.WriteAllText(path + ".bad", "first");
        File.WriteAllText(path, "{ second");
        JsonFileSettingsService.Load(path, out var problem);
        Assert.NotNull(problem);
        Assert.Equal("first", File.ReadAllText(path + ".bad"));
        Assert.Contains(Directory.GetFiles(_dir.Path, "settings.json.*.bad"), f => File.ReadAllText(f) == "{ second");
    }

    [Fact]
    public void The_rules_words_are_never_pushed_out_by_a_long_list_of_the_users_own()
    {
        var policy = new OrganizationPolicy { CustomTerms = new[] { "Project Falcon" } };
        var mine = Enumerable.Range(1, PrivacyOptions.MaxTerms).Select(i => "word" + i).ToList();
        var s = policy.Enforce(new RecorderSettings { Privacy = new PrivacyOptions { CustomTerms = mine } });
        Assert.Equal("Project Falcon", s.Privacy.CustomTerms[0]);
        Assert.Equal(PrivacyOptions.MaxTerms, s.Privacy.CustomTerms.Count);
    }

    [Fact]
    public void Saving_under_rules_keeps_the_users_own_choices_for_when_the_rules_are_lifted()
    {
        var policy = new OrganizationPolicy { CheckBeforeSaving = true, GlobalHotkeys = false, MaxScreenshots = 10 };
        var inner = new InMemorySettingsService();
        Assert.Empty(inner.TryUpdate(new RecorderSettings
        {
            RecentScreenCaptureCount = 500,
            Privacy = new PrivacyOptions { CheckBeforeSaving = false },
            Recording = new RecordingOptions { GlobalHotkeys = true },
        }));
        var service = new PolicySettingsService(inner, policy);
        var shown = service.Current;
        Assert.Equal((true, false, 10), (shown.Privacy.CheckBeforeSaving, shown.Recording.GlobalHotkeys, shown.RecentScreenCaptureCount));

        // The user changes something else and saves what is shown.
        Assert.Empty(service.TryUpdate(shown with { JpegQuality = 70 }));
        var saved = inner.Current;
        Assert.Equal(70, saved.JpegQuality);
        Assert.False(saved.Privacy.CheckBeforeSaving);
        Assert.True(saved.Recording.GlobalHotkeys);
        Assert.Equal(500, saved.RecentScreenCaptureCount);
        Assert.Equal(500, PolicyLifted(inner).RecentScreenCaptureCount);

        // A count the user really changes is theirs.
        Assert.Empty(service.TryUpdate(service.Current with { RecentScreenCaptureCount = 5 }));
        Assert.Equal(5, inner.Current.RecentScreenCaptureCount);
    }

    private static RecorderSettings PolicyLifted(ISettingsService inner) => new PolicySettingsService(inner, OrganizationPolicy.None).Current;
}

/// <summary>Files from elsewhere: damaged projects, old recordings that lie about their size, steps files among others.</summary>
public sealed class FilesFromElsewhereTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private string Project(Action<JsonObject> change)
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        var session = SampleSessions.ThreeSteps();
        session.Id = Guid.NewGuid();
        store.Create(session);
        var path = Path.Combine(_dir.Path, Guid.NewGuid().ToString("N") + ProjectFile.Extension);
        using (var fs = File.Create(path)) ProjectFile.Write(fs, session, new Dictionary<int, string>());
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var entry = zip.GetEntry("project.json")!;
            JsonObject doc;
            using (var r = entry.Open()) doc = JsonNode.Parse(r)!.AsObject();
            entry.Delete();
            change(doc);
            using var w = zip.CreateEntry("project.json").Open();
            w.Write(Encoding.UTF8.GetBytes(doc.ToJsonString()));
        }
        return path;
    }

    private static JsonObject SessionOf(JsonObject doc) =>
        (JsonObject)doc.First(p => p.Key.Equals("session", StringComparison.OrdinalIgnoreCase)).Value!;

    private static string StepsKey(JsonObject session) => session.First(p => p.Key.Equals("steps", StringComparison.OrdinalIgnoreCase)).Key;

    [Fact]
    public void A_project_with_no_step_list_or_empty_entries_opens()
    {
        var none = Project(d => { var s = SessionOf(d); s[StepsKey(s)] = null; });
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "imported"));
        Assert.Empty(ProjectFile.Import(none, store).Steps);

        var gaps = Project(d =>
        {
            var s = SessionOf(d);
            var steps = (JsonArray)s[StepsKey(s)]!;
            steps.Insert(1, null);
        });
        Assert.Equal(3, ProjectFile.Import(gaps, store).Steps.Count);
    }

    [Fact]
    public void A_damaged_project_description_says_so()
    {
        var path = Path.Combine(_dir.Path, "bad" + ProjectFile.Extension);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        using (var w = zip.CreateEntry("project.json").Open()) w.Write("{ \"format\": "u8);
        var ex = Assert.Throws<InvalidDataException>(() => ProjectFile.Import(path, new FileRecordingStore(Path.Combine(_dir.Path, "s"))));
        Assert.Contains("damaged", ex.Message);
    }

    [Fact]
    public void An_old_recording_that_holds_more_than_its_archive_says_is_refused()
    {
        var bytes = Encoding.Latin1.GetBytes(new string('x', 1000));
        Assert.Throws<InvalidDataException>(() => OldRecorderImport.ReadLatin1(new MemoryStream(bytes), 100));
        Assert.Throws<InvalidDataException>(() => OldRecorderImport.ReadLatin1(new MemoryStream(bytes), OldRecorderImport.MaxArchiveBytes + 1));
        Assert.Equal(1000, OldRecorderImport.ReadLatin1(new MemoryStream(bytes), 1000).Length);
        Assert.Equal(1000, OldRecorderImport.ReadLatin1(new MemoryStream(bytes), 4000).Length);   // shorter than said: what is there
    }

    [Fact]
    public void The_guide_index_finds_steps_files_among_other_data_files()
    {
        var session = SampleSessions.ThreeSteps();
        File.WriteAllText(Path.Combine(_dir.Path, "guide.json"), StepsJson.Write(session));
        File.WriteAllText(Path.Combine(_dir.Path, "data.json"), "{ \"rows\": [" + string.Join(",", Enumerable.Range(0, 20000)) + "] }");
        File.WriteAllText(Path.Combine(_dir.Path, "broken.json"), new string(' ', 5000) + "{ nope");
        var found = Assert.Single(GuideIndex.Find(_dir.Path));
        Assert.EndsWith("guide.json", found.Path);
        Assert.Equal(3, found.Steps);
    }

    [Fact]
    public async Task A_playlist_never_replaces_files_it_was_not_allowed_to_and_checks_before_making_anything()
    {
        const string playlist = """
            {
              "schema": "clicktrail.playlist.v1", "title": "Basics",
              "defaults": { "canvas": { "resolution": "VGA", "fps": 15 } },
              "videos": [
                { "title": "One", "scenes": [ { "kind": "card", "title": "First", "seconds": 1 } ] },
                { "title": "Two", "scenes": [ { "kind": "card", "title": "Second", "seconds": 1 } ] }
              ]
            }
            """;
        var folder = Path.Combine(_dir.Path, "Basics");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "02 - Two.description.txt"), "mine");
        var studio = new VideoStudio(new VideoWriter());
        var ex = await Assert.ThrowsAsync<ExportException>(() => studio.RenderPlaylistAsync(VideoPlaylist.FromJson(playlist), folder, overwrite: false));
        Assert.Equal(ExportError.DestinationExists, ex.Error);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(folder, "02 - Two.description.txt")));
        Assert.False(File.Exists(Path.Combine(folder, "01 - One.mp4")));   // nothing was made first
    }

    [Fact]
    public void Videos_and_projects_take_full_size_screenshots_and_documents_take_the_size_limit()
    {
        foreach (var f in new[] { ExportFormat.Mp4, ExportFormat.Gif, ExportFormat.Project, ExportFormat.Json })
            Assert.False(RecordingExporter.ForDocuments(f), f.ToString());
        foreach (var f in new[] { ExportFormat.Pdf, ExportFormat.Docx, ExportFormat.Html, ExportFormat.Markdown, ExportFormat.MarkdownZip })
            Assert.True(RecordingExporter.ForDocuments(f), f.ToString());
    }

    [Fact]
    public void A_file_copied_over_another_is_whole_or_not_at_all()
    {
        var target = Path.Combine(_dir.Path, "video.mp4");
        File.WriteAllText(target, "old");
        Assert.ThrowsAny<IOException>(() => ResilientIO.CopyAtomic(Path.Combine(_dir.Path, "missing.mp4"), target));
        Assert.Equal("old", File.ReadAllText(target));
        Assert.Single(Directory.GetFiles(_dir.Path));   // no half-written copy left beside it

        var source = Path.Combine(_dir.Path, "new.mp4");
        File.WriteAllBytes(source, Enumerable.Range(0, 3_000_000).Select(i => (byte)i).ToArray());
        ResilientIO.CopyAtomic(source, target);
        Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(target));
    }

    [Fact]
    public void Words_to_look_for_are_made_into_patterns_once()
    {
        var a = SensitiveText.CustomPattern("Project Falcon");
        Assert.NotNull(a);
        Assert.Same(a, SensitiveText.CustomPattern("Project Falcon"));
    }
}

/// <summary>Documents: long words in PDFs, pictures in single-file web pages, packed screenshots in PDFs.</summary>
public sealed class DocumentFixesTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    [Fact]
    public void A_very_long_word_in_a_PDF_is_broken_into_lines_quickly()
    {
        var word = new string('w', 20000);
        PdfDocumentWriter.Wrap(new string('w', 500), PdfDocumentWriter.Font.Regular, 10, 200);   // the code made ready first
        // The best of five: other tests running at the same time can slow one run, but not all of them. Breaking the
        // word by measuring ever longer pieces takes seconds every time.
        long best = long.MaxValue;
        IReadOnlyList<string> lines = Array.Empty<string>();
        for (int run = 0; run < 5 && best >= 200; run++)
        {
            var clock = Stopwatch.StartNew();
            lines = PdfDocumentWriter.Wrap(word, PdfDocumentWriter.Font.Regular, 10, 200).ToList();
            best = Math.Min(best, clock.ElapsedMilliseconds);
        }
        Assert.Equal(word, string.Concat(lines));
        Assert.All(lines, l => Assert.True(PdfDocumentWriter.Measure(l, PdfDocumentWriter.Font.Regular, 10) <= 200));
        Assert.True(best < 1000, $"Wrapping took {best} ms at best.");
    }

    private (FileRecordingStore Store, RecordingSession Session) WithPicture(Action<Stream> png)
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store-" + Guid.NewGuid().ToString("N")));
        var session = SampleSessions.ThreeSteps();
        session.Id = Guid.NewGuid();
        store.Create(session);
        using (var s = store.CreateScreenshot(session.Id, 1, out var rel))
        {
            png(s);
            session.Steps[0].ScreenshotFile = rel;
        }
        session.Steps[0].ScreenshotStatus = ScreenshotStatus.Captured;
        store.Save(session);
        return (store, session);
    }

    [Fact]
    public async Task A_single_file_web_page_holds_each_picture_once()
    {
        var (store, session) = WithPicture(s => { using var f = FakeCapture.NewFrame(); new WicPngEncoder().EncodePng(f, s); });
        var result = await new RecordingExporter(store).ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "page.html"), ExportFormat.Html));
        var html = File.ReadAllText(result.OutputPath);
        int pictures = html.Split("data:image/").Length - 1;
        Assert.Equal(1, pictures);
        Assert.DoesNotContain("href=\"data:", html);
    }

    /// <summary>A gradient, so a picture whose rows are undone wrongly looks nothing like it.</summary>
    private static byte[] Gradient(int w, int h)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int i = (y * w + x) * 4;
            px[i] = (byte)(x * 255 / w); px[i + 1] = (byte)(y * 255 / h); px[i + 2] = (byte)((x ^ y) & 0xFF); px[i + 3] = 255;
        }
        return px;
    }

    private static void Png(Stream s, int w, int h, PixelFormat format)
    {
        var source = BitmapSource.Create(w, h, 96, 96, format, null, Gradient(w, h), w * 4);
        var encoder = new PngBitmapEncoder { Interlace = PngInterlaceOption.Off };
        encoder.Frames.Add(BitmapFrame.Create(source));
        encoder.Save(s);
    }

    private static async Task<byte[]> FirstPage(string pdf) => await PdfPages.PixelsAsync(await PdfPages.OpenAsync(pdf));

    [Fact]
    public async Task Screenshots_kept_packed_in_a_PDF_look_the_same_as_unpacked_ones()
    {
        const int w = 400, h = 260;
        var (rgbStore, rgbSession) = WithPicture(s => Png(s, w, h, PixelFormats.Bgr32));    // how the app saves screenshots
        var (rgbaStore, rgbaSession) = WithPicture(s => Png(s, w, h, PixelFormats.Bgra32)); // the same pixels, unpacked when saved
        var shot = rgbaStore.ResolveScreenshot(rgbaSession.Id, rgbaSession.Steps[0].ScreenshotFile)!;
        Assert.Equal(6, File.ReadAllBytes(shot)[25]);   // that one really is a PNG with transparency, so it takes the other way

        var packed = await new RecordingExporter(rgbStore).ExportAsync(new ExportRequest(rgbSession, Path.Combine(_dir.Path, "packed.pdf"), ExportFormat.Pdf));
        var unpacked = await new RecordingExporter(rgbaStore).ExportAsync(new ExportRequest(rgbaSession, Path.Combine(_dir.Path, "unpacked.pdf"), ExportFormat.Pdf));
        Assert.Contains("/Predictor 15", Encoding.Latin1.GetString(File.ReadAllBytes(packed.OutputPath)));
        Assert.DoesNotContain("/Predictor", Encoding.Latin1.GetString(File.ReadAllBytes(unpacked.OutputPath)));

        var a = await FirstPage(packed.OutputPath);
        var b = await FirstPage(unpacked.OutputPath);
        Assert.Equal(b.Length, a.Length);
        Assert.True(a.AsSpan().SequenceEqual(b), "The packed screenshot looks different on the page.");
        Assert.True(a.Distinct().Count() > 50);   // the page really shows the gradient
    }

    [Fact]
    public void A_packed_screenshot_with_damaged_data_is_refused_not_embedded()
    {
        using var ms = new MemoryStream();
        Png(ms, 40, 30, PixelFormats.Bgr32);
        var png = ms.ToArray();
        Assert.NotNull(PdfDocumentWriter.RgbImage.Packed(png));
        var cut = png[..(png.Length - 40)];   // part of the picture data missing
        Assert.ThrowsAny<Exception>(() => PdfDocumentWriter.RgbImage.FromFile(cut));
    }
}

/// <summary>The window: opening a project, a screenshot window from an earlier recording, typing in the search box.</summary>
public sealed class WindowSafetyTests : IDisposable
{
    private readonly FakeRecordingService _rec = new();
    private readonly FakeMessages _messages = new();
    private readonly FakeEditor _editor = new();
    private readonly TempDir _dir = new();
    private readonly RecorderViewModel _vm;

    public WindowSafetyTests()
    {
        _vm = new RecorderViewModel(_rec, new InMemorySettingsService(), new FakeExporter(), new FileRecordingStore(_dir.Path),
            new FakeCapture(), new FakeCommentUi(), _messages, new FakeFiles(), new FakeDialogs(), new NullShell(), new FakeClock(), new FakeOverlay(), _editor);
    }

    public void Dispose() => _dir.Dispose();

    private async Task ToReview()
    {
        await _vm.StartAsync();
        await _vm.StopAsync();
        Assert.Equal(ClickTrail.Core.State.RecorderState.Review, _vm.State);
    }

    [Fact]
    public async Task A_project_that_cannot_be_opened_leaves_the_open_recording_as_it_was()
    {
        await ToReview();
        var open = _rec.Session;
        var bad = Path.Combine(_dir.Path, "bad" + ProjectFile.Extension);
        File.WriteAllText(bad, "not a project");
        _messages.Answers.Enqueue(PromptResult.No);   // do not save the current one first
        Assert.False(await _vm.OpenProjectAsync(bad));
        Assert.Contains(_messages.Errors, e => e.Contains("could not be opened"));
        Assert.Equal(ClickTrail.Core.State.RecorderState.Review, _vm.State);
        Assert.Same(open, _rec.Session);
        Assert.Null(_rec.ClosedWithDelete);   // not closed, nothing deleted
        Assert.Single(_vm.ReviewSteps);
    }

    [Fact]
    public async Task A_screenshot_window_from_an_earlier_recording_changes_nothing_in_this_one()
    {
        await ToReview();
        var earlier = _vm.ReviewSteps[0];
        _messages.Answers.Enqueue(PromptResult.No);
        await _vm.NewRecordingAsync();
        await _vm.StopAsync();
        var now = _vm.ReviewSteps[0];
        Assert.Equal(earlier.Number, now.Number);

        Assert.False(await _vm.RedactAsync(earlier, new[] { new PixelRect(0, 0, 5, 5) }));
        Assert.Empty(_editor.Redactions);
        Assert.Contains(_messages.Errors, e => e.Contains("no longer open"));
        Assert.False(_vm.CanRevertImage(earlier));

        Assert.True(await _vm.RedactAsync(now, new[] { new PixelRect(0, 0, 5, 5) }));
        Assert.Single(_editor.Redactions);
    }

    [Fact]
    public async Task Typing_in_the_search_box_filters_without_rebuilding_the_steps()
    {
        await _vm.StartAsync();
        foreach (var (n, text) in new[] { (2, "Open the settings"), (3, "Select Save"), (4, "Open the help"), (5, "Close the window") })
            _rec.Session!.Steps.Add(new RecordedStep { Number = n, Description = text, DescriptionEdited = true, ScreenshotStatus = ScreenshotStatus.Disabled });
        await _vm.StopAsync();
        var all = _vm.ReviewSteps;
        Assert.Equal(5, all.Count);
        StepViewModel Item(string text) => all.Single(s => s.Step.Description == text);

        int changes = 0;
        _vm.ReviewItems.CollectionChanged += (_, _) => changes++;
        _vm.SearchText = "Open";
        Assert.Equal(new[] { Item("Open the settings"), Item("Open the help") }, _vm.ReviewSteps);   // the same items, not new ones
        Assert.Equal("2 steps match the search.", ((ReviewHeaderViewModel)_vm.ReviewItems[0]).FilterText);
        Assert.True(changes <= 4, $"{changes} list changes for one letter.");

        changes = 0;
        _vm.SearchText = "Open the s";
        Assert.Equal(new[] { Item("Open the settings") }, _vm.ReviewSteps);
        Assert.True(changes <= 2, $"{changes} list changes.");

        _vm.SearchText = "";
        Assert.Equal(all, _vm.ReviewSteps);                         // all back, in order
        Assert.False(((ReviewHeaderViewModel)_vm.ReviewItems[0]).IsFiltered);
    }
}

/// <summary>The assistant server keeps answering: odd requests, failing tools, cancelled requests, pings while busy.</summary>
public sealed class AssistantServerTests
{
    private sealed class LineFeed : TextReader
    {
        private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
        public void Send(string line) => _lines.Writer.TryWrite(line);
        public void End() => _lines.Writer.TryComplete();
        public override async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
        {
            try { return await _lines.Reader.ReadAsync(cancellationToken); }
            catch (ChannelClosedException) { return null; }
        }
    }

    private sealed class LineSink : TextWriter
    {
        public Channel<string> Lines { get; } = Channel.CreateUnbounded<string>();
        public override Encoding Encoding => Encoding.UTF8;
        public override Task WriteLineAsync(string? value) { Lines.Writer.TryWrite(value ?? ""); return Task.CompletedTask; }
        public async Task<JsonObject> NextAsync() =>
            JsonNode.Parse(await Lines.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)))!.AsObject();
    }

    private static string Call(int id, string tool) =>
        new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = new JsonObject() },
        }.ToJsonString();

    [Fact]
    public async Task A_method_that_is_not_text_is_answered_as_an_invalid_request()
    {
        var server = new McpServer(null, () => Array.Empty<string>());
        var answer = await server.HandleLineAsync("""{"jsonrpc":"2.0","id":1,"method":5}""");
        Assert.Equal(-32600, answer!["error"]!["code"]!.GetValue<int>());
        Assert.Null(await server.HandleLineAsync("""{"jsonrpc":"2.0","method":{"a":1}}"""));
    }

    [Fact]
    public async Task A_tool_that_fails_in_an_unexpected_way_reports_it_and_the_server_goes_on()
    {
        var server = new McpServer(null, () => Array.Empty<string>(),
            runRecorder: (_, _) => throw new System.ComponentModel.Win32Exception(5, "Access is denied"));
        var answer = await server.HandleLineAsync(Call(3, "start_recording"));
        var result = answer!["result"]!;
        Assert.True(result["isError"]!.GetValue<bool>());
        Assert.Contains("start_recording did not work", result.ToJsonString());
        Assert.NotNull((await server.HandleLineAsync("""{"jsonrpc":"2.0","id":4,"method":"ping"}"""))!["result"]);
    }

    [Fact]
    public async Task A_ping_is_answered_while_a_tool_works_and_a_cancelled_request_stops_without_an_answer()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new McpServer(null, () => Array.Empty<string>(), runRecorder: async (_, ct) =>
        {
            started.SetResult();
            try { await Task.Delay(Timeout.Infinite, ct); }
            catch (OperationCanceledException) { stopped.SetResult(); throw; }
            return 0;
        });
        var input = new LineFeed();
        var output = new LineSink();
        var run = server.RunAsync(input, output);

        input.Send(Call(7, "start_recording"));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        input.Send("""{"jsonrpc":"2.0","id":8,"method":"ping"}""");
        Assert.Equal(8, (await output.NextAsync())["id"]!.GetValue<int>());   // answered while the tool still works

        input.Send("""{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":7}}""");
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(10));
        input.Send("""{"jsonrpc":"2.0","id":9,"method":"tools/list"}""");
        Assert.Equal(9, (await output.NextAsync())["id"]!.GetValue<int>());   // the next answer: 7 gets none

        input.End();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(output.Lines.Reader.TryRead(out _));
    }

    [Fact]
    public async Task A_cancel_notice_of_an_odd_shape_is_ignored_and_the_server_goes_on()
    {
        var server = new McpServer(null, () => Array.Empty<string>());
        var input = new LineFeed();
        var output = new LineSink();
        var run = server.RunAsync(input, output);
        input.Send("""{"jsonrpc":"2.0","method":"notifications/cancelled","params":[7]}""");
        input.Send("""{"jsonrpc":"2.0","method":"notifications/cancelled","params":"7"}""");
        input.Send("""{"jsonrpc":"2.0","method":"notifications/cancelled"}""");
        input.Send("""{"jsonrpc":"2.0","id":2,"method":"ping"}""");
        Assert.Equal(2, (await output.NextAsync())["id"]!.GetValue<int>());
        input.End();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(run.IsCompletedSuccessfully);
    }

    private static string Render(int id, JsonObject extra)
    {
        var args = new JsonObject
        {
            ["composition"] = """{ "schema": "clicktrail.video.v1", "title": "T", "scenes": [ { "kind": "card", "title": "One", "seconds": 1 }, { "kind": "card", "title": "Two", "seconds": 1 } ] }""",
            ["output"] = Path.Combine(Path.GetTempPath(), "never-made-" + Guid.NewGuid().ToString("N") + ".mp4"),
        };
        foreach (var (k, v) in extra) args[k] = v?.DeepClone();
        return new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = "render_video", ["arguments"] = args },
        }.ToJsonString();
    }

    /// <summary>A voice that notes how the program stands among the others while it speaks.</summary>
    private sealed class NotingVoice : INarrator
    {
        public System.Diagnostics.ProcessPriorityClass? Seen { get; private set; }
        public bool IsAvailable => true;
        public IReadOnlyList<string> Voices => new[] { "Test voice" };
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default)
        {
            Seen = Standing();
            return Task.FromResult<PcmAudio?>(new PcmAudio(22_050, new short[22_050]));
        }
    }

    private static System.Diagnostics.ProcessPriorityClass Standing()
    {
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        return me.PriorityClass;
    }

    [Fact]
    public async Task While_an_assistants_video_is_made_other_programs_go_first()
    {
        var (voice, before) = (new NotingVoice(), Standing());
        var server = new McpServer(null, () => Array.Empty<string>(), studio: new VideoStudio(new ClickTrail.Windows.VideoWriter(voice) { CacheFolder = null }));
        var call = new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "check_video",
                ["arguments"] = new JsonObject { ["measure"] = true, ["composition"] = """{ "schema": "clicktrail.video.v1", "title": "T", "scenes": [ { "kind": "card", "title": "A", "narration": "Words that are said to see who goes first." } ] }""" },
            },
        };
        Assert.Null((await server.HandleLineAsync(call.ToJsonString()))!["error"]);
        Assert.Equal(System.Diagnostics.ProcessPriorityClass.BelowNormal, voice.Seen);
        Assert.Equal(before, Standing());

        // Held twice, it lasts until the last one is let go, and letting go twice counts once.
        var (one, two) = (new LowPriority(), new LowPriority());
        one.Dispose();
        one.Dispose();
        Assert.Equal(System.Diagnostics.ProcessPriorityClass.BelowNormal, Standing());
        two.Dispose();
        Assert.Equal(before, Standing());
    }

    [Fact]
    public async Task Numbers_given_as_text_are_read_and_the_organisations_formats_are_kept_to()
    {
        // Only documents may be saved here: no render starts, whatever else the call says.
        var policy = new OrganizationPolicy { AllowedFormats = new[] { "pdf" } };
        var server = new McpServer(null, () => Array.Empty<string>(), studio: new VideoStudio(new ClickTrail.Windows.VideoWriter()), policy: policy);
        string Answer(JsonObject? a) => a?.ToJsonString() ?? "(no answer)";

        var text = Answer(await server.HandleLineAsync(Render(1, new JsonObject { ["first_scene"] = "1", ["last_scene"] = 2, ["from"] = null })));
        Assert.Contains("does not allow", text);                       // "1" was read as a number: the check went on to the format
        Assert.DoesNotContain("whole number", text);
        Assert.Contains("must be a number", Answer(await server.HandleLineAsync(Render(2, new JsonObject { ["first_scene"] = "one" }))));
        Assert.Contains("must be a whole number", Answer(await server.HandleLineAsync(Render(3, new JsonObject { ["first_scene"] = 1.5 }))));
        Assert.Contains("must be a number", Answer(await server.HandleLineAsync(Render(4, new JsonObject { ["to"] = "soon" }))));
        Assert.Contains("does not allow", Answer(await server.HandleLineAsync(Render(5, new JsonObject { ["to"] = " 12.5 " }))));
    }
}
