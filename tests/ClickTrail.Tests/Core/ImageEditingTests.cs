using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Export;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Tests.Export;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Image editing (hide, pixelate, blur, draw, crop, close-up, replace, revert) and step merge / split / include.</summary>
public sealed class ImageEditingTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FileRecordingStore _store;
    private readonly WicPngEncoder _png = new();
    private readonly WpfClickAnnotationRenderer _annotator = new();
    private readonly SessionEditor _editor;
    private readonly RecordingSession _session;

    public ImageEditingTests()
    {
        _store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        _editor = new SessionEditor(_store, _png, _png, _annotator);
        _session = SampleSessions.ThreeSteps();
        _session.Id = Guid.NewGuid();
        _store.Create(_session);
        WriteStepImage(1, 640, 400, checker: true);
        WriteStepImage(2, 640, 400, checker: false);
        _session.Steps[0].ScreenshotBounds = new PixelRect(1000, 500, 1280, 800); // captured at 2x, stored at half size
        _session.Steps[0].Pointer = new PixelPoint(1000 + 200, 500 + 100);
        _store.Save(_session);
    }

    public void Dispose()
    {
        _annotator.Dispose();
        _dir.Dispose();
    }

    private static CapturedFrame Frame(int w, int h, bool checker)
    {
        var f = CapturedFrame.Allocate(new PixelRect(0, 0, w, h));
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int i = y * f.Stride + x * 4;
            byte v = checker ? (byte)(((x / 4 + y / 4) % 2) * 255) : (byte)200;
            f.Pixels[i] = v; f.Pixels[i + 1] = v; f.Pixels[i + 2] = v; f.Pixels[i + 3] = 255;
        }
        return f;
    }

    private void WriteStepImage(int step, int w, int h, bool checker)
    {
        using var frame = Frame(w, h, checker);
        using (var s = _store.CreateScreenshot(_session.Id, step, out var rel))
        {
            _png.EncodePng(frame, s);
            _session.Steps[step - 1].ScreenshotFile = rel;
        }
        _session.Steps[step - 1].ScreenshotStatus = ScreenshotStatus.Captured;
    }

    private CapturedFrame Load(int step)
    {
        using var fs = File.OpenRead(_store.ResolveScreenshot(_session.Id, _session.Steps[step - 1].ScreenshotFile)!);
        return _png.DecodePng(fs);
    }

    private static (int B, int G, int R) Pixel(CapturedFrame f, int x, int y)
    {
        int i = y * f.Stride + x * 4;
        return (f.Pixels[i], f.Pixels[i + 1], f.Pixels[i + 2]);
    }

    private static double Variance(CapturedFrame f, PixelRect r)
    {
        double sum = 0, sq = 0; int n = 0;
        for (int y = r.Y; y < r.Bottom; y++)
        for (int x = r.X; x < r.Right; x++) { double v = f.Pixels[y * f.Stride + x * 4]; sum += v; sq += v * v; n++; }
        double mean = sum / n;
        return sq / n - mean * mean;
    }

    /// <summary>True when a pixel within 2 px is clearly the mark red (anti-aliasing softens single pixels).</summary>
    private static bool AnyMarkColour(CapturedFrame f, int cx, int cy)
    {
        for (int y = cy - 2; y <= cy + 2; y++)
        for (int x = cx - 2; x <= cx + 2; x++)
        {
            var (b, g, r) = Pixel(f, x, y);
            if (r > 180 && g < 100 && b < 100) return true;
        }
        return false;
    }

    private string[] ImageFiles() => Directory.GetFiles(Path.Combine(_dir.Path, "store", _session.Id.ToString("N"), "img"));

    [Fact]
    public void Pixelate_and_blur_destroy_detail_inside_the_area_only()
    {
        using var f = Frame(200, 120, checker: true);
        var inside = new PixelRect(20, 20, 80, 60);
        Assert.True(ImageOps.Pixelate(f, inside));
        Assert.True(Variance(f, new PixelRect(20, 20, 10, 10)) < 1); // one flat block
        Assert.True(Variance(f, new PixelRect(120, 20, 60, 60)) > 10_000); // outside: untouched checkerboard

        using var g = Frame(200, 120, checker: true);
        Assert.True(ImageOps.Blur(g, inside));
        Assert.True(Variance(g, new PixelRect(40, 40, 40, 20)) < 400);
        Assert.True(Variance(g, new PixelRect(120, 20, 60, 60)) > 10_000);

        Assert.False(ImageOps.Blur(g, new PixelRect(500, 500, 10, 10))); // outside the image
    }

    [Theory]
    [InlineData(100, 80)]     // top-left click: close-up goes bottom-right
    [InlineData(1800, 1000)]  // bottom-right click: close-up goes top-left
    public void Close_up_is_placed_away_from_the_click_and_inside_the_image(int x, int y)
    {
        var c = ImageOps.CloseUpFor(1920, 1080, new PixelPoint(x, y))!;
        var image = new PixelRect(0, 0, 1920, 1080);
        Assert.Equal(c.Target, c.Target.Intersect(image));
        Assert.Equal(c.Source, c.Source.Intersect(image));
        Assert.Equal(c.Source.Width * 2, c.Target.Width);
        Assert.False(c.Target.Contains(new PixelPoint(x, y)));
        Assert.True(c.Source.Contains(new PixelPoint(Math.Clamp(x, c.Source.X, c.Source.Right - 1), y)));
        Assert.Null(ImageOps.CloseUpFor(200, 100, new PixelPoint(10, 10))); // too small to help
    }

    [Fact]
    public void Click_position_maps_from_screen_to_stored_image_pixels()
    {
        Assert.Equal(new PixelPoint(100, 50), ImageOps.ClickInImage(_session.Steps[0], 640, 400));
        Assert.Null(ImageOps.ClickInImage(_session.Steps[1], 640, 400)); // no click recorded
    }

    [Fact]
    public void Drawing_and_crop_change_the_image_and_revert_restores_it()
    {
        var original = File.ReadAllBytes(_store.ResolveScreenshot(_session.Id, _session.Steps[1].ScreenshotFile)!);
        var edit = new ImageEdit(new[]
        {
            new ImageMark(MarkKind.Arrow, new PixelPoint(50, 50), new PixelPoint(300, 200)),
            new ImageMark(MarkKind.Box, new PixelPoint(350, 50), new PixelPoint(500, 150)),
            new ImageMark(MarkKind.Number, new PixelPoint(560, 300), new PixelPoint(560, 300), Number: 1),
            new ImageMark(MarkKind.Text, new PixelPoint(60, 300), new PixelPoint(60, 300), "Click here"),
        });

        Assert.True(_editor.EditImage(_session, 2, edit));
        if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } snap) { Directory.CreateDirectory(snap); File.Copy(_store.ResolveScreenshot(_session.Id, _session.Steps[1].ScreenshotFile)!, Path.Combine(snap, "edited-draw.png"), true); }
        using (var drawn = Load(2))
        {
            Assert.True(AnyMarkColour(drawn, 175, 125), "the arrow's line is drawn");
            Assert.True(AnyMarkColour(drawn, 350, 100), "the box's left edge is drawn");
            Assert.True(AnyMarkColour(drawn, 560, 300), "the number circle is drawn");
            Assert.Equal((200, 200, 200), Pixel(drawn, 600, 30)); // untouched background
        }
        Assert.True(_editor.CanRevertImage(_session, 2));
        Assert.False(_session.IsSaved);

        Assert.True(_editor.EditImage(_session, 2, new ImageEdit(Array.Empty<ImageMark>(), Crop: new PixelRect(100, 50, 300, 200))));
        using (var cropped = Load(2)) Assert.Equal((300, 200), (cropped.Width, cropped.Height));

        Assert.True(_editor.RevertImage(_session, 2));
        using (var back = Load(2)) Assert.Equal((640, 400), (back.Width, back.Height));
        Assert.True(_editor.RevertImage(_session, 2));
        Assert.Equal(original, File.ReadAllBytes(_store.ResolveScreenshot(_session.Id, _session.Steps[1].ScreenshotFile)!));
        Assert.False(_editor.CanRevertImage(_session, 2));
        Assert.Equal(2, ImageFiles().Length); // the kept versions were cleaned up
    }

    [Fact]
    public void Crop_keeps_the_click_position_right_for_a_later_close_up()
    {
        Assert.True(_editor.EditImage(_session, 1, new ImageEdit(Array.Empty<ImageMark>(), Crop: new PixelRect(50, 20, 400, 300))));
        // Click was at (100,50) in the 640x400 image; after the crop it is at (50,30) in the 400x300 image.
        Assert.Equal(new PixelPoint(50, 30), ImageOps.ClickInImage(_session.Steps[0], 400, 300));
    }

    [Fact]
    public void Hiding_removes_every_earlier_version_so_nothing_hidden_survives()
    {
        Assert.True(_editor.EditImage(_session, 1, new ImageEdit(new[] { new ImageMark(MarkKind.Box, new PixelPoint(10, 10), new PixelPoint(100, 100)) })));
        Assert.True(_editor.CanRevertImage(_session, 1));
        Assert.Equal(3, ImageFiles().Length); // two screenshots + one kept version

        var hide = new ImageEdit(new[]
        {
            new ImageMark(MarkKind.Hide, new PixelPoint(200, 100), new PixelPoint(300, 200)),
            new ImageMark(MarkKind.Pixelate, new PixelPoint(400, 100), new PixelPoint(500, 200)),
            new ImageMark(MarkKind.Blur, new PixelPoint(400, 250), new PixelPoint(500, 350)),
        }, CloseUp: new CloseUp(new PixelRect(200, 100, 100, 100), new PixelRect(20, 200, 200, 200)));
        Assert.True(_editor.EditImage(_session, 1, hide));

        Assert.False(_editor.CanRevertImage(_session, 1));
        Assert.Equal(2, ImageFiles().Length);
        Assert.Equal(3, _session.Steps[0].RedactedAreas);
        using var f = Load(1);
        if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } snap) { Directory.CreateDirectory(snap); File.Copy(_store.ResolveScreenshot(_session.Id, _session.Steps[0].ScreenshotFile)!, Path.Combine(snap, "edited-hide.png"), true); }
        Assert.Equal((0, 0, 0), Pixel(f, 250, 150));
        // The close-up of the hidden area shows black too: hiding is applied before the close-up is drawn.
        Assert.Equal((0, 0, 0), Pixel(f, 120, 300));
    }

    [Fact]
    public void Edits_that_change_nothing_are_refused()
    {
        Assert.False(_editor.EditImage(_session, 1, new ImageEdit(Array.Empty<ImageMark>())));
        Assert.False(_editor.EditImage(_session, 1, new ImageEdit(new[] { new ImageMark(MarkKind.Text, new PixelPoint(1, 1), new PixelPoint(1, 1), "  ") })));
        Assert.False(_editor.EditImage(_session, 3, new ImageEdit(new[] { new ImageMark(MarkKind.Hide, new PixelPoint(1, 1), new PixelPoint(50, 50)) }))); // no screenshot
        var noDrawing = new SessionEditor(_store, _png, _png);
        Assert.Throws<NotSupportedException>(() => noDrawing.EditImage(_session, 1,
            new ImageEdit(new[] { new ImageMark(MarkKind.Arrow, new PixelPoint(1, 1), new PixelPoint(80, 80)) })));
    }

    [Fact]
    public void Replacing_a_missing_screenshot_creates_a_new_file_and_counts_it_as_captured()
    {
        _session.Steps[2].ScreenshotStatus = ScreenshotStatus.Failed;
        _session.FailedCaptures = 1;
        using var picture = Frame(120, 80, checker: false);
        Assert.True(_editor.ReplaceScreenshot(_session, 3, picture));
        var step = _session.Steps[2];
        Assert.True(step.HasScreenshot);
        Assert.Equal(0, _session.FailedCaptures);
        Assert.DoesNotContain(step.ScreenshotFile, new[] { _session.Steps[0].ScreenshotFile, _session.Steps[1].ScreenshotFile });
        using var f = Load(3);
        Assert.Equal((120, 80), (f.Width, f.Height));

        using var other = Frame(64, 64, checker: true);
        Assert.True(_editor.ReplaceScreenshot(_session, 1, other));
        Assert.Null(_session.Steps[0].ScreenshotBounds);
        Assert.True(_editor.RevertImage(_session, 1));
        using var back = Load(1);
        Assert.Equal(640, back.Width);
        Assert.NotNull(_session.Steps[0].ScreenshotBounds);
    }

    [Fact]
    public void Merge_split_and_include_are_undoable_review_edits()
    {
        var review = new ReviewEditor(_store);
        _session.Steps[1].Comment = "Second note";
        Assert.True(review.MergeWithNext(_session, 1));
        Assert.Equal(2, _session.Steps.Count);
        Assert.Equal("User left-clicked “File” in Example Editor, then user comment", _session.Steps[0].Description);
        Assert.Equal("Second note", _session.Steps[0].Comment);
        Assert.Equal(new[] { 1, 2 }, _session.Steps.Select(s => s.Number));
        Assert.True(review.Undo(_session));
        Assert.Equal(3, _session.Steps.Count);

        var copy = review.Split(_session, 1)!;
        Assert.Equal(4, _session.Steps.Count);
        Assert.Equal(2, copy.Number);
        Assert.NotEqual(_session.Steps[0].ScreenshotFile, copy.ScreenshotFile);
        Assert.Equal(File.ReadAllBytes(_store.ResolveScreenshot(_session.Id, _session.Steps[0].ScreenshotFile)!),
                     File.ReadAllBytes(_store.ResolveScreenshot(_session.Id, copy.ScreenshotFile)!));

        Assert.True(review.SetIncluded(_session, 3, false));
        Assert.False(review.SetIncluded(_session, 3, false)); // no change
        Assert.True(_session.Steps[2].ExcludeFromExport);
        Assert.True(review.Undo(_session));
        Assert.False(_session.Steps[2].ExcludeFromExport);
        Assert.False(review.MergeWithNext(_session, 4)); // last step has no next
    }

    [Fact]
    public async Task Steps_left_out_are_missing_from_every_export_but_kept_in_a_project()
    {
        _session.Steps[1].ExcludeFromExport = true;
        var exporter = new RecordingExporter(_store);

        var txt = await exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_dir.Path, "g.txt"), ExportFormat.Text));
        var text = File.ReadAllText(txt.OutputPath);
        Assert.DoesNotContain("The expected option is missing.", text);
        Assert.Contains("2. ", text);       // renumbered: the old step 3 is now step 2
        Assert.DoesNotContain("3. ", text);

        var project = await exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_dir.Path, "g.ctrail"), ExportFormat.Project));
        var reopened = ProjectFile.Import(project.OutputPath, new FileRecordingStore(Path.Combine(_dir.Path, "other")));
        Assert.Equal(3, reopened.Steps.Count);
        Assert.True(reopened.Steps[1].ExcludeFromExport);
        Assert.NotSame(_session, _session.ForExport()); // a copy when steps are left out
        Assert.Equal(3, _session.Steps.Count); // the original is untouched
    }

    [Fact]
    public void Imported_pictures_become_opaque_and_oversized_ones_are_refused()
    {
        StaTest.Run(() =>
        {
            var px = new byte[] { 0, 0, 255, 0, /* transparent red */ 255, 0, 0, 255 /* opaque blue */ };
            var bmp = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, px, 8);
            using var f = ImageImport.FromBitmap(bmp);
            Assert.Equal((255, 255, 255), Pixel(f, 0, 0));
            Assert.Equal((255, 0, 0), Pixel(f, 1, 0));

            var wide = BitmapSource.Create(ImageImport.MaxSide + 1, 1, 96, 96, PixelFormats.Gray8, null, new byte[ImageImport.MaxSide + 1], ImageImport.MaxSide + 1);
            Assert.Throws<InvalidDataException>(() => ImageImport.FromBitmap(wide));
        });
        var notPicture = Path.Combine(_dir.Path, "x.png");
        File.WriteAllText(notPicture, "not a picture");
        Assert.Throws<InvalidDataException>(() => ImageImport.FromFile(notPicture));
    }
}

/// <summary>The screenshot editor's tools, undo and apply paths (no window needed).</summary>
public sealed class ScreenshotEditorViewModelTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private StepViewModel Step(int w, int h, PixelPoint? pointer = null)
    {
        var path = Path.Combine(_dir.Path, Guid.NewGuid().ToString("N") + ".png");
        using (var f = CapturedFrame.Allocate(new PixelRect(0, 0, w, h)))
        {
            Array.Fill(f.Pixels, (byte)255);
            using var s = File.Create(path);
            new WicPngEncoder().EncodePng(f, s);
        }
        return new StepViewModel(new RecordedStep
        {
            Number = 1, Description = "d", ScreenshotFile = "x", ScreenshotStatus = ScreenshotStatus.Captured,
            Pointer = pointer, ScreenshotBounds = pointer is null ? null : new PixelRect(0, 0, w, h),
        }, () => path);
    }

    [Fact]
    public void Tools_make_marks_in_image_pixels_and_undo_removes_them_one_by_one()
    {
        StaTest.Run(() =>
        {
            ImageEdit? applied = null;
            var step = Step(800, 600, new PixelPoint(100, 100));
            var vm = new ScreenshotViewerViewModel(new[] { step }, step, (_, _) => Task.FromResult(true), false,
                (_, e) => { applied = e; return Task.FromResult(true); }, EditTool.Arrow);
            Assert.True(vm.IsEditing);
            Assert.Equal(EditTool.Arrow, vm.Tool);

            // The view shows the image at half size: view units are doubled into image pixels.
            vm.AddMark(10, 10, 100, 60, 400, 300);
            Assert.Equal(new ImageMark(MarkKind.Arrow, new PixelPoint(20, 20), new PixelPoint(200, 120)), Assert.Single(vm.PendingMarks));

            vm.Tool = EditTool.Number;
            vm.AddMark(50, 50, 50, 50, 400, 300);
            vm.AddMark(80, 50, 80, 50, 400, 300);
            Assert.Equal(new[] { 1, 2 }, vm.PendingMarks.Where(m => m.Kind == MarkKind.Number).Select(m => m.Number));

            vm.Tool = EditTool.Text;
            vm.AddMark(5, 5, 5, 5, 400, 300); // no text typed: nothing placed
            vm.CalloutText = "Here";
            vm.AddMark(5, 5, 5, 5, 400, 300);
            Assert.Equal("Here", vm.PendingMarks.Last().Text);

            vm.Tool = EditTool.Crop;
            vm.AddMark(0, 0, 200, 150, 400, 300);
            Assert.Equal(new PixelRect(0, 0, 400, 300), vm.PendingCrop);

            Assert.True(vm.CloseUpOfClickCommand.CanExecute());
            vm.CloseUpOfClickCommand.Execute();
            Assert.NotNull(vm.PendingCloseUp);

            vm.UndoCommand.Execute();
            Assert.Null(vm.PendingCloseUp);
            vm.UndoCommand.Execute();
            Assert.Null(vm.PendingCrop);
            Assert.Equal(4, vm.PendingMarks.Count);

            vm.Tool = EditTool.Crop;
            vm.AddMark(0, 0, 200, 150, 400, 300);
            Assert.True(vm.ApplyAsync().GetAwaiter().GetResult());
            Assert.NotNull(applied);
            Assert.Equal(4, applied!.Marks.Count);
            Assert.Equal(new PixelRect(0, 0, 400, 300), applied.Crop);
            Assert.False(vm.IsEditing);
            Assert.False(vm.HasPending);
        });
    }

    [Fact]
    public void Only_hiding_goes_through_the_redaction_path_and_drawing_needs_the_editor()
    {
        StaTest.Run(() =>
        {
            IReadOnlyList<PixelRect>? redacted = null;
            var step = Step(400, 300);
            var redactOnly = new ScreenshotViewerViewModel(new[] { step }, step, (_, r) => { redacted = r; return Task.FromResult(true); }, startRedacting: true);
            Assert.False(redactOnly.CanEdit);
            Assert.False(redactOnly.StartEditCommand.CanExecute());
            redactOnly.Tool = EditTool.Arrow; // not available without the editor
            Assert.Equal(EditTool.Hide, redactOnly.Tool);
            redactOnly.AddMark(10, 10, 60, 60, 400, 300);
            Assert.True(redactOnly.ApplyAsync().GetAwaiter().GetResult());
            Assert.Equal(new PixelRect(10, 10, 50, 50), Assert.Single(redacted!));
            Assert.False(redactOnly.CloseUpOfClickCommand.CanExecute()); // no editor, no click

            int edits = 0;
            var both = new ScreenshotViewerViewModel(new[] { step }, step, (_, _) => Task.FromResult(true), false,
                (_, _) => { edits++; return Task.FromResult(true); }, EditTool.Pixelate);
            Assert.Contains("pixelate", both.Hint);
            both.AddMark(10, 10, 60, 60, 400, 300);
            Assert.True(both.ApplyAsync().GetAwaiter().GetResult());
            Assert.Equal(1, edits);
        });
    }
}
