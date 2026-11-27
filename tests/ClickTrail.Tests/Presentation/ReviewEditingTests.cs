using ClickTrail.Core.Editing;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.State;
using ClickTrail.Core.Storage;
using ClickTrail.Export;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Presentation.Views;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>Real session editing against the file store and WIC PNG codec.</summary>
public sealed class SessionEditorTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FileRecordingStore _store;
    private readonly WicPngEncoder _codec = new();
    private readonly SessionEditor _editor;
    private readonly RecordingSession _session;

    public SessionEditorTests()
    {
        _store = new FileRecordingStore(_dir.Path);
        _editor = new SessionEditor(_store, _codec, _codec);
        _session = new RecordingSession { StartedAt = DateTimeOffset.Now, IsSaved = true };
        _store.Create(_session);
        for (int n = 1; n <= 3; n++) AddStep(n);
        _store.Save(_session);
    }

    public void Dispose() => _dir.Dispose();

    private void AddStep(int n)
    {
        using var frame = CapturedFrame.Allocate(new PixelRect(0, 0, 40, 30));
        Array.Fill(frame.Pixels, (byte)200);
        using (var s = _store.CreateScreenshot(_session.Id, n, out var rel))
        {
            _codec.EncodePng(frame, s);
            _session.Steps.Add(new RecordedStep
            {
                Number = n, Description = "step " + n, ScreenshotFile = rel, ScreenshotStatus = ScreenshotStatus.Captured,
                Timestamp = _session.StartedAt,
            });
        }
    }

    private CapturedFrame Decode(int stepNumber)
    {
        var path = _store.ResolveScreenshot(_session.Id, _session.Steps.First(s => s.Number == stepNumber).ScreenshotFile)!;
        using var fs = File.OpenRead(path);
        return _codec.DecodePng(fs);
    }

    [Fact]
    public void Removing_a_step_deletes_its_screenshot_renumbers_and_persists()
    {
        var removedFile = _store.ResolveScreenshot(_session.Id, _session.Steps[1].ScreenshotFile)!;
        Assert.True(_editor.RemoveStep(_session, 2));
        // Kept on disk so the removal can be undone; never exported (no step refers to it) and purged on save.
        Assert.True(File.Exists(removedFile));
        Assert.Equal(1, _editor.PurgeRemovedScreenshots(_session));
        Assert.False(File.Exists(removedFile));
        Assert.Equal(new[] { 1, 2 }, _session.Steps.Select(s => s.Number));
        Assert.Equal(new[] { "step 1", "step 3" }, _session.Steps.Select(s => s.Description));
        Assert.False(_session.IsSaved);
        var reloaded = _store.Load(_session.Id)!;
        Assert.Equal(new[] { "step 1", "step 3" }, reloaded.Steps.Select(s => s.Description));
        Assert.True(reloaded.Steps[1].HasScreenshot); // old file name, new number
        Assert.False(_editor.RemoveStep(_session, 99));
    }

    [Fact]
    public void Redaction_blacks_out_only_the_areas_permanently_and_atomically()
    {
        Assert.True(_editor.Redact(_session, 1, new[] { new PixelRect(5, 5, 10, 8), new PixelRect(35, 25, 50, 50) }));
        using var f = Decode(1);
        int Px(int x, int y) => BitConverter.ToInt32(f.Pixels, y * f.Stride + x * 4) & 0xFFFFFF;
        Assert.Equal(0, Px(5, 5));
        Assert.Equal(0, Px(14, 12));
        Assert.Equal(0, Px(39, 29));          // second area, clipped to the image
        Assert.NotEqual(0, Px(15, 5));        // just outside the first area
        Assert.NotEqual(0, Px(20, 20));
        Assert.Equal(2, _session.Steps[0].RedactedAreas);
        Assert.False(_session.IsSaved);
        Assert.Empty(Directory.GetFiles(Path.Combine(_store.SessionFolder(_session.Id), "img"), "*.tmp"));
        Assert.Equal(2, _store.Load(_session.Id)!.Steps[0].RedactedAreas);
    }

    [Fact]
    public void Redaction_outside_the_image_or_without_screenshot_does_nothing()
    {
        Assert.False(_editor.Redact(_session, 1, new[] { new PixelRect(500, 500, 10, 10) }));
        _session.Steps[2].ScreenshotStatus = ScreenshotStatus.Expired;
        Assert.False(_editor.Redact(_session, 3, new[] { new PixelRect(1, 1, 5, 5) }));
        Assert.Equal(0, _session.Steps[0].RedactedAreas);
    }

    [Fact]
    public async Task Exports_use_the_redacted_image_and_say_so()
    {
        _editor.Redact(_session, 1, new[] { new PixelRect(0, 0, 40, 30) });
        _editor.RemoveStep(_session, 3);
        var outDir = Path.Combine(_dir.Path, "out");
        Directory.CreateDirectory(outDir);
        var result = await new RecordingExporter(_store).ExportAsync(new ExportRequest(_session, Path.Combine(outDir, "Edited.md"), ExportFormat.Markdown));
        var md = await File.ReadAllTextAsync(result.OutputPath);
        Assert.Contains("- Steps: 2", md);
        Assert.Contains("*Parts of this screenshot were redacted.*", md);
        Assert.DoesNotContain("step-0003.png", md);
        using var fs = File.OpenRead(Path.Combine(outDir, "Edited", "screenshots", "step-0001.png"));
        using var exported = _codec.DecodePng(fs);
        Assert.All(Enumerable.Range(0, 40 * 30), i => Assert.Equal(0, BitConverter.ToInt32(exported.Pixels, (i / 40) * exported.Stride + (i % 40) * 4) & 0xFFFFFF));
    }
}

public class RedactionGeometryTests
{
    [Fact]
    public void View_rectangle_maps_to_image_pixels_rounding_outwards()
    {
        // Image 1920x1080 shown at 960x540 (half size). Drag from (100.2, 50.6) to (10.1, 20.3) - reversed corners.
        var r = RedactionGeometry.ViewToImage(100.2, 50.6, 10.1, 20.3, 960, 540, 1920, 1080);
        Assert.Equal(new PixelRect(20, 40, 181, 62), r);
    }

    [Fact]
    public void Rectangles_are_clipped_to_the_image()
    {
        var r = RedactionGeometry.ViewToImage(-20, -20, 30, 30, 100, 100, 200, 200);
        Assert.Equal(new PixelRect(0, 0, 60, 60), r);
        Assert.True(RedactionGeometry.ViewToImage(150, 150, 160, 160, 100, 100, 200, 200).IsEmpty);
    }

    [Fact]
    public void Image_to_view_round_trips()
    {
        var (x, y, w, h) = RedactionGeometry.ImageToView(new PixelRect(20, 40, 180, 60), 960, 540, 1920, 1080);
        Assert.Equal((10, 20, 90, 30), (x, y, w, h));
    }
}

public sealed class ReviewEditingViewModelTests : IDisposable
{
    private readonly FakeRecordingService _rec = new();
    private readonly FakeMessages _messages = new();
    private readonly FakeEditor _editor = new();
    private readonly FakeExporter _exporter = new();
    private readonly TempDir _dir = new();
    private readonly RecorderViewModel _vm;

    public ReviewEditingViewModelTests()
    {
        _vm = new RecorderViewModel(_rec, new InMemorySettingsService(), _exporter, new FileRecordingStore(_dir.Path), new FakeCapture(),
            new FakeCommentUi(), _messages, new FakeFiles(), new FakeDialogs(), new NullShell(), new FakeClock(), new FakeOverlay(), _editor);
    }

    public void Dispose() => _dir.Dispose();

    [Fact]
    public async Task Remove_needs_confirmation_and_rebuilds_the_review()
    {
        await _vm.StartAsync();
        await _vm.StopAsync();
        _rec.Session!.Steps.Add(new RecordedStep { Number = 2, Description = "second", ScreenshotStatus = ScreenshotStatus.Disabled });
        _rec.Session.IsSaved = true;
        var step = new StepViewModel(_rec.Session.Steps[0], () => null);
        bool rebuilt = false;
        _vm.ReviewRebuilt += (_, _) => rebuilt = true;

        _messages.YesNoAnswer = false;
        Assert.False(_vm.RemoveStep(step));
        Assert.Empty(_editor.Removed);

        _messages.YesNoAnswer = true;
        Assert.True(_vm.RemoveStep(step));
        Assert.Equal(new[] { 1 }, _editor.Removed);
        Assert.True(rebuilt);
        Assert.Equal("second", Assert.Single(_vm.ReviewSteps).Step.Description);
        Assert.Equal(1, _vm.ReviewSteps[0].Number);
        Assert.True(_vm.HasUnsavedRecording);
    }

    [Fact]
    public async Task Redaction_needs_confirmation_and_marks_the_recording_unsaved()
    {
        await _vm.StartAsync();
        await _vm.StopAsync();
        _rec.Session!.IsSaved = true;
        var step = _vm.ReviewSteps[0];
        var rects = new[] { new PixelRect(1, 1, 5, 5) };
        _messages.YesNoAnswer = false;
        Assert.False(await _vm.RedactAsync(step, rects));
        Assert.Empty(_editor.Redactions);
        _messages.YesNoAnswer = true;
        Assert.True(await _vm.RedactAsync(step, rects));
        Assert.Equal(1, _editor.Redactions.Single().Step);
        Assert.True(step.IsRedacted);
        Assert.Contains("Redacted areas: 1", step.Details); // the details under this step's screenshot
        Assert.True(_vm.HasUnsavedRecording);
    }

    [Fact]
    public async Task Editing_is_unavailable_while_recording_or_saving()
    {
        await _vm.StartAsync();
        Assert.False(_vm.CanEdit);
        await _vm.StopAsync();
        Assert.True(_vm.CanEdit);
        var step = _vm.ReviewSteps[0];
        _exporter.Gate = new TaskCompletionSource();
        var save = _vm.SaveAsync();
        Assert.Equal(RecorderState.Exporting, _vm.State);
        Assert.False(_vm.CanEdit);
        Assert.False(_vm.RemoveStepCommand.CanExecute(step));
        Assert.False(_vm.RemoveStep(step));
        _exporter.Gate.SetResult();
        await save;
        Assert.True(_vm.RemoveStepCommand.CanExecute(step));
    }
}

/// <summary>The viewer's redaction mode with a real image (WPF on an STA thread).</summary>
public sealed class ScreenshotViewerRedactionTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private string WritePng(int w, int h)
    {
        var path = Path.Combine(_dir.Path, "shot.png");
        using var frame = CapturedFrame.Allocate(new PixelRect(0, 0, w, h));
        Array.Fill(frame.Pixels, (byte)180);
        using var fs = File.Create(path);
        new WicPngEncoder().EncodePng(frame, fs);
        return path;
    }

    [Fact]
    public void Drawn_areas_map_to_image_pixels_and_apply_through_the_editor_callback()
    {
        var path = WritePng(400, 200);
        StaTest.Run(() =>
        {
            var app = System.Windows.Application.Current!;
            if (app.Resources.MergedDictionaries.Count == 0)
                app.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/ClickTrail.Presentation;component/Themes/Classic.xaml"),
                });
            var step = new StepViewModel(new RecordedStep { Number = 1, Description = "d", ScreenshotFile = "x", ScreenshotStatus = ScreenshotStatus.Captured }, () => path);
            IReadOnlyList<PixelRect>? applied = null;
            var vm = new ScreenshotViewerViewModel(new[] { step }, step,
                (s, rects) => { applied = rects; return Task.FromResult(true); }, startRedacting: true);
            var window = new ScreenshotViewerWindow(vm) { Width = 1000, Height = 700, ShowActivated = false, Left = -20000 };
            window.Show();
            window.UpdateLayout();
            Assert.True(vm.IsRedacting);
            Assert.Equal(400, vm.ImagePixelWidth);

            // The image is shown at its natural size (DownOnly), so view units equal image pixels here.
            window.AddRedaction(new System.Windows.Point(10, 20), new System.Windows.Point(110, 70));
            window.AddRedaction(new System.Windows.Point(0, 0), new System.Windows.Point(1, 1)); // too small: ignored
            Assert.Equal(new PixelRect(10, 20, 100, 50), Assert.Single(vm.PendingRedactions));

            vm.UndoRedactionCommand.Execute();
            Assert.Empty(vm.PendingRedactions);
            window.AddRedaction(new System.Windows.Point(10, 20), new System.Windows.Point(110, 70));
            Assert.True(vm.ApplyRedactionCommand.CanExecute());
            Assert.True(vm.ApplyAsync().GetAwaiter().GetResult());
            Assert.Equal(new PixelRect(10, 20, 100, 50), Assert.Single(applied!));
            Assert.False(vm.IsRedacting);
            Assert.Empty(vm.PendingRedactions);
            Assert.False(vm.PreviousCommand.CanExecute()); // single step
            window.Close();
        });
    }

    [Fact]
    public void Redaction_is_unavailable_without_an_editor_or_screenshot()
    {
        StaTest.Run(() =>
        {
            var noShot = new StepViewModel(new RecordedStep { Number = 1, Description = "d" }, () => null);
            var vm = new ScreenshotViewerViewModel(new[] { noShot }, noShot, (s, r) => Task.FromResult(true), startRedacting: true);
            Assert.False(vm.CanRedact);
            Assert.False(vm.IsRedacting);
            var path = WritePng(10, 10);
            var shot = new StepViewModel(new RecordedStep { Number = 1, Description = "d", ScreenshotFile = "x", ScreenshotStatus = ScreenshotStatus.Captured }, () => path);
            var readOnly = new ScreenshotViewerViewModel(new[] { shot }, shot);
            Assert.False(readOnly.StartRedactionCommand.CanExecute());
        });
    }
}
