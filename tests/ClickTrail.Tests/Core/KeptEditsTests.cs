using System.IO;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>A step remembers the edits of its screenshot, so that another picture can get them too.</summary>
public sealed class KeptEditsTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FileRecordingStore _store;
    private readonly WicPngEncoder _png = new();
    private readonly WpfClickAnnotationRenderer _annotator = new();
    private readonly SessionEditor _editor;
    private readonly RecordingSession _session = new() { Id = Guid.NewGuid(), StartedAt = new DateTimeOffset(2026, 3, 1, 10, 0, 0, TimeSpan.Zero) };

    public KeptEditsTests()
    {
        _store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        _editor = new SessionEditor(_store, _png, _png, _annotator);
        _store.Create(_session);
        using var frame = Grey(640, 400, 200);
        using (var s = _store.CreateScreenshot(_session.Id, 1, out var rel))
        {
            _png.EncodePng(frame, s);
            _session.Steps.Add(new RecordedStep
            {
                Number = 1, Action = ActionKind.LeftClick, Description = "User left-clicked “Save”", ScreenshotFile = rel, ScreenshotStatus = ScreenshotStatus.Captured,
                ScreenshotBounds = new PixelRect(1000, 500, 1280, 800), Pointer = new PixelPoint(1200, 600), // on the picture: 100, 50
            });
        }
        _store.Save(_session);
    }

    public void Dispose()
    {
        _annotator.Dispose();
        _dir.Dispose();
    }

    private RecordedStep Step => _session.Steps[0];

    private static CapturedFrame Grey(int w, int h, byte value)
    {
        var f = CapturedFrame.Allocate(new PixelRect(0, 0, w, h));
        for (int i = 0; i < f.Stride * h; i++) f.Pixels[i] = i % 4 == 3 ? (byte)255 : value;
        return f;
    }

    private CapturedFrame Now()
    {
        using var file = File.OpenRead(_store.ResolveScreenshot(_session.Id, Step.ScreenshotFile)!);
        return _png.DecodePng(file);
    }

    private static int At(CapturedFrame f, int x, int y) => f.Pixels[y * f.Stride + x * 4];

    private static bool Red(CapturedFrame f, int cx, int cy)
    {
        for (int y = cy - 3; y <= cy + 3; y++)
        for (int x = cx - 3; x <= cx + 3; x++)
            if (At(f, x, y) < 100 && f.Pixels[y * f.Stride + x * 4 + 2] > 180) return true;
        return false;
    }

    private static ImageMark Mark(MarkKind kind, int x, int y, int toX, int toY, string? text = null) => new(kind, new PixelPoint(x, y), new PixelPoint(toX, toY), text);

    [Fact]
    public void Another_picture_gets_the_marks_the_hidden_area_and_the_crop()
    {
        Assert.True(_editor.EditImage(_session, 1, new ImageEdit(new[] { Mark(MarkKind.Hide, 200, 100, 300, 140) })));
        Assert.True(_editor.EditImage(_session, 1, new ImageEdit(Array.Empty<ImageMark>(), new PixelRect(50, 20, 400, 300))));
        Assert.True(_editor.EditImage(_session, 1, new ImageEdit(new[] { Mark(MarkKind.Box, 10, 10, 90, 60), Mark(MarkKind.Text, 20, 200, 20, 200, "Ask Example Person") })));
        Assert.Equal(new[] { (640, 400), (640, 400), (400, 300) }, Step.ImageEdits!.Select(m => (m.Width, m.Height)));
        var bounds = Step.ScreenshotBounds;

        // A new picture of the whole window, twice as large: everything again.
        using var large = Grey(1280, 800, 90);
        var kept = _editor.KeptFor(_session, 1, 1280, 800)!;
        Assert.Equal((0, 2, 1, true, false, true), (kept.From, kept.Marks, kept.Hidden, kept.Cut, kept.CloseUp, kept.Click));
        Assert.Equal("the place of the click, 2 marks, a hidden area and the crop", kept.Says);
        Assert.True(_editor.ReplaceAndKeep(_session, 1, large));
        using (var now = Now())
        {
            Assert.Equal((800, 600), (now.Width, now.Height));
            Assert.Equal(0, At(now, 400, 200));   // (200+50, 120) before the crop, twice as large: hidden
            Assert.Equal(90, At(now, 700, 500));  // the new picture
            Assert.True(Red(now, 100, 20));       // the box
        }
        Assert.Equal((1, 3), (Step.RedactedAreas, Step.ImageEdits!.Count));
        Assert.Equal(bounds, Step.ScreenshotBounds); // the click is where it was
        Assert.Equal(new PixelRect(400, 200, 200, 80), Step.ImageEdits[0].Edit.Marks[0].Area);
        // The step is as it is kept.
        var stored = _store.Load(_session.Id)!.Steps[0];
        Assert.Equal((3, "Ask Example Person"), (stored.ImageEdits!.Count, stored.ImageEdits[2].Edit.Marks[1].Text));
        Assert.DoesNotContain("isUsable", File.ReadAllText(Path.Combine(_store.FolderOf(_session.Id)!, FileRecordingStore.MetadataFile), System.Text.Encoding.UTF8), StringComparison.OrdinalIgnoreCase);

        // Back: the old picture with its own edits.
        Assert.True(_editor.RevertImage(_session, 1));
        using (var now = Now()) Assert.Equal((400, 300, 200), (now.Width, now.Height, At(now, 350, 250)));
        Assert.Equal((640, 400), (Step.ImageEdits![0].Width, Step.ImageEdits[0].Height));
    }

    [Fact]
    public void A_picture_like_a_later_state_gets_only_what_came_after()
    {
        _editor.EditImage(_session, 1, new ImageEdit(Array.Empty<ImageMark>(), new PixelRect(100, 0, 300, 300)));
        _editor.EditImage(_session, 1, new ImageEdit(new[] { Mark(MarkKind.Number, 150, 150, 150, 150) with { Number = 1 } }));
        // The user has cut the new picture already.
        using var small = Grey(150, 150, 90);
        var kept = _editor.KeptFor(_session, 1, 150, 150)!;
        Assert.Equal((1, "the place of the click and a mark"), (kept.From, kept.Says));
        Assert.True(_editor.ReplaceAndKeep(_session, 1, small));
        using (var now = Now())
        {
            Assert.Equal((150, 150), (now.Width, now.Height));
            Assert.True(Red(now, 75, 66) || Red(now, 80, 75) || Red(now, 66, 75));
        }
        Assert.Equal(new PixelRect(1200, 500, 600, 600), Step.ScreenshotBounds);
        Assert.Equal(new PixelPoint(0, 25), ImageOps.ClickInImage(Step, 150, 150));
    }

    [Fact]
    public void A_picture_of_another_shape_starts_afresh()
    {
        _editor.EditImage(_session, 1, new ImageEdit(new[] { Mark(MarkKind.Arrow, 10, 10, 100, 100) }));
        Assert.Null(_editor.KeptFor(_session, 1, 500, 500));
        using var square = Grey(500, 500, 90);
        Assert.True(_editor.ReplaceAndKeep(_session, 1, square));
        Assert.Equal((null, null), ((object?)Step.ImageEdits, (object?)Step.ScreenshotBounds));
        // And one that is told not to keep anything.
        _editor.EditImage(_session, 1, new ImageEdit(new[] { Mark(MarkKind.Arrow, 10, 10, 100, 100) }));
        using var other = Grey(500, 500, 40);
        Assert.True(_editor.ReplaceScreenshot(_session, 1, other));
        Assert.Null(Step.ImageEdits);
        using var now = Now();
        Assert.False(Red(now, 100, 100));
        // Nothing to keep: nothing to ask.
        Step.Pointer = null;
        Assert.Null(_editor.KeptFor(_session, 1, 500, 500));
        Assert.Null(_editor.KeptFor(_session, 9, 500, 500));
    }

    [Fact]
    public void A_hidden_area_never_gets_smaller_by_rounding()
    {
        var made = new MadeEdit(new ImageEdit(new[] { Mark(MarkKind.Hide, 11, 7, 20, 13) }, new PixelRect(1, 1, 99, 59), new CloseUp(new PixelRect(3, 3, 11, 11), new PixelRect(50, 30, 22, 22))), 100, 60, null);
        for (int w = 34; w < 330; w += 7)
        {
            int h = (int)Math.Round(w * 0.6);
            var (edit, x, y) = (made.For(w, h), w / 100.0, h / 60.0);
            var area = edit.Marks[0].Area;
            Assert.True(area.X <= 11 * x + 1e-3 && area.Y <= 7 * y + 1e-3 && area.Right >= 20 * x - 1e-3 && area.Bottom >= 13 * y - 1e-3, $"{w}×{h}: {area}");
            Assert.True(edit.Crop!.Value.Right <= w && edit.Crop.Value.Bottom <= h);
        }
        Assert.Same(made.Edit, made.For(100, 60));
        Assert.True(MadeEdit.SameShape(1920, 1080, 1280, 720) && MadeEdit.SameShape(1366, 768, 1920, 1080) && !MadeEdit.SameShape(1920, 1080, 1920, 1200) && !MadeEdit.SameShape(0, 0, 10, 10));
    }

    [Fact]
    public void Black_boxes_of_the_viewer_are_kept_too_and_the_new_picture_is_never_stored_without_them()
    {
        Assert.True(_editor.Redact(_session, 1, new[] { new PixelRect(5, 5, 50, 20) }));
        using var other = Grey(640, 400, 90);
        Assert.True(_editor.ReplaceAndKeep(_session, 1, other));
        using (var now = Now()) Assert.Equal((0, 90), (At(now, 30, 15), At(now, 100, 100)));
        Assert.Equal(90, At(other, 30, 15)); // the picture given is not changed
        // The version to go back to is the old picture, with its box.
        Assert.True(_editor.RevertImage(_session, 1));
        using (var now = Now()) Assert.Equal((0, 200), (At(now, 30, 15), At(now, 100, 100)));
    }

    [Fact]
    public void A_picture_changed_elsewhere_stays_the_steps_own()
    {
        _editor.EditImage(_session, 1, new ImageEdit(new[] { Mark(MarkKind.Hide, 200, 100, 300, 140) }));
        var bounds = Step.ScreenshotBounds;
        using var changed = Grey(640, 400, 120);
        Assert.True(_editor.TakeBack(_session, 1, changed));
        Assert.Equal((bounds, 1, 1), (Step.ScreenshotBounds, Step.RedactedAreas, Step.ImageEdits!.Count));
        Assert.True(_editor.CanRevertImage(_session, 1));
        using var cut = Grey(300, 300, 120); // cut there: where the click was is not known any more
        Assert.True(_editor.TakeBack(_session, 1, cut));
        Assert.Equal((null, 1), (Step.ScreenshotBounds, Step.RedactedAreas));
        Assert.False(_editor.TakeBack(_session, 5, cut));
    }

    [Fact]
    public async Task Projects_carry_the_edits_and_words_changed_later_are_changed_in_them_too()
    {
        _editor.EditImage(_session, 1, new ImageEdit(new[] { Mark(MarkKind.Text, 20, 200, 20, 200, "Ask Example Person") }));
        var review = new ReviewEditor(_store);
        Assert.Equal(1, review.ReplaceText(_session, t => t?.Replace("Example Person", "[user]", StringComparison.Ordinal)));
        Assert.Equal("Ask [user]", Step.ImageEdits![0].Edit.Marks[0].Text);
        var path = Path.Combine(_dir.Path, "guide.ctrail");
        await new RecordingExporter(_store).ExportAsync(new ExportRequest(_session, path, ExportFormat.Project));
        using (var doc = ProjectFile.Open(path)) Assert.Equal("Ask [user]", doc.Session.Steps[0].ImageEdits![0].Edit.Marks[0].Text);
        var imported = ProjectFile.Import(path, _store);
        Assert.Equal((640, 400), (imported.Steps[0].ImageEdits![0].Width, imported.Steps[0].ImageEdits![0].Height));

        // A file that says nonsense: the step stays, its edits go.
        Step.ImageEdits = new() { new MadeEdit(new ImageEdit(new[] { Mark((MarkKind)99, 0, 0, 5, 5) }), 640, 400, null) };
        await new RecordingExporter(_store).ExportAsync(new ExportRequest(_session, path, ExportFormat.Project, OverwriteConfirmed: true));
        using (var doc = ProjectFile.Open(path)) Assert.Null(doc.Session.Steps[0].ImageEdits);
        Step.ImageEdits = new() { new MadeEdit(null!, 640, 400, null) };
        await new RecordingExporter(_store).ExportAsync(new ExportRequest(_session, path, ExportFormat.Project, OverwriteConfirmed: true));
        using (var doc = ProjectFile.Open(path)) Assert.Null(doc.Session.Steps[0].ImageEdits);
    }

    [Fact]
    public void Undo_keeps_the_edits_of_the_picture_as_it_is_now()
    {
        var review = new ReviewEditor(_store);
        review.EditDescription(_session, 1, "Save it.");
        _editor.EditImage(_session, 1, new ImageEdit(new[] { Mark(MarkKind.Box, 10, 10, 90, 60) }));
        Assert.True(review.Undo(_session));
        Assert.Single(Step.ImageEdits!);
        var copy = review.Split(_session, 1)!;
        Assert.Single(copy.ImageEdits!);
    }
}
