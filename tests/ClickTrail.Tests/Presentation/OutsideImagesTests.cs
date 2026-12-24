using System.IO;
using System.Windows;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Presentation.Views;
using ClickTrail.Tests.Export;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>A screenshot that is changed in another program and comes back, and one that gets the marks of the old one.</summary>
public sealed class OutsideImagesTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly FakeMessages _messages = new() { YesNoAnswer = true };
    private readonly FakeFiles _files = new();
    private readonly NullShell _shell = new();
    private readonly FakeRecordingService _rec = new();
    private readonly WpfClickAnnotationRenderer _annotator = new();
    private readonly WicPngEncoder _png = new();

    public void Dispose()
    {
        _annotator.Dispose();
        _dir.Dispose();
    }

    /// <summary>A review of three steps with pictures 120, 121 and 122 pixels wide.</summary>
    private async Task<(RecorderViewModel Vm, FileRecordingStore Store, RecordingSession Session)> Review()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "sessions"));
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null); // what is put off for later is done at once
        var vm = new RecorderViewModel(_rec, _settings, new FakeExporter(), store, new FakeCapture(), new FakeCommentUi(), _messages, _files, new FakeDialogs(), _shell,
            new FakeClock(), new FakeOverlay(), new SessionEditor(store, _png, _png, _annotator), new FakeEditUi(), new ReviewEditor(store));
        SynchronizationContext.SetSynchronizationContext(context);
        await vm.StartAsync();
        await vm.StopAsync();
        var (session, made) = (_rec.Session!, StepLibraryTests.Recording(store, 120, "One", "Two", "Three"));
        store.Create(session);
        session.Steps.Clear();
        foreach (var s in made.Steps)
        {
            var bytes = File.ReadAllBytes(store.ResolveScreenshot(made.Id, s.ScreenshotFile)!);
            using (var target = store.CreateScreenshot(session.Id, s.Number, out var rel))
            {
                target.Write(bytes);
                s.ScreenshotFile = rel;
            }
            session.Steps.Add(s);
        }
        vm.SearchText = " ";
        vm.SearchText = "";
        return (vm, store, session);
    }

    private void Paint(string path, int width, byte grey, int height = 40)
    {
        using var frame = CapturedFrame.Allocate(new PixelRect(0, 0, width, height));
        for (int i = 0; i < frame.Stride * height; i++) frame.Pixels[i] = i % 4 == 3 ? (byte)255 : grey;
        using var file = File.Create(path);
        _png.EncodePng(frame, file);
    }

    private byte Colour(FileRecordingStore store, RecordingSession session, int step)
    {
        using var file = File.OpenRead(store.ResolveScreenshot(session.Id, session.Steps[step - 1].ScreenshotFile)!);
        using var frame = _png.DecodePng(file);
        return frame.Pixels[4 * 60];
    }

    [Fact]
    public async Task What_is_saved_in_another_program_comes_back_and_can_be_reverted()
    {
        var (vm, store, session) = await Review();
        var step = vm.ReviewSteps[1];
        byte before = Colour(store, session, 2);
        Assert.True(vm.EditOutside(step));
        var (path, program) = Assert.Single(_shell.Pictures);
        Assert.Equal(("Step 2.png", null), (Path.GetFileName(path), program));
        Assert.StartsWith(store.FolderOf(session.Id)!, path);
        Assert.Contains("comes back here", step.OutsideNote);
        vm.Outside.Look();
        Assert.False(vm.CanRevertImage(step)); // nothing was saved yet

        Paint(path, 121, 77);
        vm.Outside.Look();
        Assert.Equal(77, Colour(store, session, 2));
        Assert.Contains("Changed in another program", vm.ReviewSteps[1].OutsideNote);
        Assert.True(vm.CanRevertImage(vm.ReviewSteps[1]));

        // Once more, from another place in the list: it is the same step.
        Assert.True(vm.MoveStepTo(vm.ReviewSteps[1], 1));
        Assert.NotNull(vm.ReviewSteps[0].OutsideNote);
        Paint(path, 121, 99);
        vm.Outside.Look();
        Assert.Equal(99, Colour(store, session, 1));

        // Asked for again, the program gets the same file.
        Assert.True(vm.EditOutside(vm.ReviewSteps[0]));
        Assert.Equal(path, _shell.Pictures[^1].Path);
        // Something that is no picture is told and changes nothing.
        File.WriteAllText(path, "no picture");
        vm.Outside.Look();
        Assert.Contains("could not be used", vm.ReviewSteps[0].OutsideNote);
        Assert.Equal(99, Colour(store, session, 1));

        await vm.RevertImageAsync(vm.ReviewSteps[0]);
        await vm.RevertImageAsync(vm.ReviewSteps[0]);
        Assert.Equal(before, Colour(store, session, 1));

        vm.EndOutsideCommand.Execute(vm.ReviewSteps[0]);
        Assert.Null(vm.ReviewSteps[0].OutsideNote);
        Assert.False(File.Exists(path));
        Assert.Empty(_messages.Errors);
    }

    [Fact]
    public async Task What_is_hidden_does_not_come_back_from_a_copy_that_still_shows_it()
    {
        var (vm, store, session) = await Review();
        vm.EditOutside(vm.ReviewSteps[0]);
        var path = _shell.Pictures[0].Path;
        Assert.True(await vm.EditImageAsync(vm.ReviewSteps[0], new ImageEdit(new[] { new ImageMark(MarkKind.Hide, new PixelPoint(0, 0), new PixelPoint(100, 40)) })));
        Assert.Contains("hidden", vm.ReviewSteps[0].OutsideNote);
        Assert.False(File.Exists(path));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Paint(path, 120, 77); // the other program saves all the same
        vm.Outside.Look();
        Assert.Equal(0, Colour(store, session, 1));

        vm.EditOutside(vm.ReviewSteps[1]);
        path = _shell.Pictures[^1].Path;
        Assert.True(await vm.RedactAsync(vm.ReviewSteps[1], new[] { new PixelRect(0, 0, 100, 40) }));
        Assert.False(File.Exists(path));
        // When the review is done, nothing of it stays outside.
        vm.EditOutside(vm.ReviewSteps[2]);
        path = _shell.Pictures[^1].Path;
        session.IsSaved = true;
        Assert.True(await vm.RequestCloseAsync());
        Assert.False(File.Exists(path));
        Assert.False(vm.Outside.IsOpen(session.Id, session.Steps[2].ScreenshotFile));
    }

    [Fact]
    public async Task The_program_of_the_settings_is_used_and_one_that_does_not_start_is_told()
    {
        var (vm, _, session) = await Review();
        Assert.Empty(_settings.TryUpdate(_settings.Current with { ImageEditor = @"C:\Programs\Example\pictures.exe" }));
        Assert.True(vm.EditOutside(vm.ReviewSteps[0]));
        Assert.Equal(@"C:\Programs\Example\pictures.exe", _shell.Pictures[0].Program);
        vm.EndOutside(vm.ReviewSteps[0]);
        _shell.PicturesOpen = false;
        Assert.False(vm.EditOutside(vm.ReviewSteps[0]));
        Assert.Contains("“pictures.exe” could not be started", Assert.Single(_messages.Errors));
        Assert.False(vm.Outside.IsOpen(session.Id, session.Steps[0].ScreenshotFile));
        Assert.Null(vm.ReviewSteps[0].OutsideNote);
        Assert.Contains(_settings.TryUpdate(_settings.Current with { ImageEditor = "pictures" }), e => e.Contains("image editor", StringComparison.Ordinal));
        Assert.NotEmpty(_settings.TryUpdate(_settings.Current with { ImageEditor = @"C:\Programs\Example\pictures.cmd" }));
    }

    [Fact]
    public async Task A_change_is_heard_of_without_being_asked_for()
    {
        using var outside = new OutsideImages { Quiet = TimeSpan.FromMilliseconds(80) };
        var (source, id) = (Path.Combine(_dir.Path, "source.png"), Guid.NewGuid());
        Paint(source, 100, 10);
        var heard = System.Threading.Channels.Channel.CreateUnbounded<(Guid, string)>();
        outside.Saved += (recording, screenshot) => heard.Writer.TryWrite((recording, screenshot));
        var path = outside.Begin(id, "img/0001.png", source, _dir.Path, "Step 1");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        Paint(path, 100, 20);
        Assert.Equal((id, "img/0001.png"), await heard.Reader.ReadAsync(limit.Token));
        // A program that writes a new file beside it and then changes the names.
        var beside = Path.Combine(_dir.Path, "new.png");
        Paint(beside, 100, 30);
        File.Move(beside, path, overwrite: true);
        Assert.Equal((id, "img/0001.png"), await heard.Reader.ReadAsync(limit.Token));
        // The same picture written again is no change.
        File.WriteAllBytes(path, File.ReadAllBytes(path));
        await Task.Delay(400);
        Assert.False(heard.Reader.TryRead(out _));
        // Two pictures with one name, and none left behind.
        var second = outside.Begin(id, "img/0002.png", source, _dir.Path, "Step 1");
        Assert.Equal("Step 1 (2).png", Path.GetFileName(second));
        outside.Dispose();
        Assert.False(File.Exists(path) || File.Exists(second) || Directory.Exists(Path.Combine(_dir.Path, "outside")));
    }

    [Fact]
    public async Task A_new_picture_can_keep_the_marks()
    {
        var (vm, store, session) = await Review();
        await vm.EditImageAsync(vm.ReviewSteps[0], new ImageEdit(new[] { new ImageMark(MarkKind.Hide, new PixelPoint(50, 0), new PixelPoint(70, 40)), new ImageMark(MarkKind.Box, new PixelPoint(5, 5), new PixelPoint(30, 30)) }));
        _files.OpenPath = Path.Combine(_dir.Path, "new.png");
        Paint(_files.OpenPath, 240, 77, 80);
        _messages.Questions.Clear();
        Assert.True(vm.ReplaceScreenshotFromFile(vm.ReviewSteps[0]));
        Assert.Contains("has a mark and a hidden area.\n\nPut them on the new picture too, at the same places?", Assert.Single(_messages.Questions));
        using (var file = File.OpenRead(store.ResolveScreenshot(session.Id, session.Steps[0].ScreenshotFile)!))
        using (var frame = _png.DecodePng(file))
            Assert.Equal((240, 0, 77), (frame.Width, frame.Pixels[4 * 120], frame.Pixels[4 * 200]));
        Assert.Equal(1, session.Steps[0].RedactedAreas);

        _messages.YesNoAnswer = false;
        Assert.True(vm.ReplaceScreenshotFromFile(vm.ReviewSteps[0]));
        Assert.Equal((0, (byte)77), (session.Steps[0].RedactedAreas, Colour(store, session, 1)));
        // Nothing to keep: no question.
        _messages.Questions.Clear();
        Assert.True(vm.ReplaceScreenshotFromFile(vm.ReviewSteps[1]));
        Assert.Empty(_messages.Questions);
    }

    [Fact]
    public void The_review_says_that_a_picture_is_open_elsewhere() => StaTest.Run(() =>
    {
        if (Application.Current!.Resources.MergedDictionaries.Count == 0)
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(ThemeService.ControlsUri) });
        var vm = Review();
        Assert.True(vm.IsCompleted);
        vm.Result.Vm.EditOutside(vm.Result.Vm.ReviewSteps[0]);
        var view = new ReviewView { DataContext = vm.Result.Vm };
        ReviewRenderingTests.Snapshot(ThemeVariant.ModernLight, "outside", 900, 420, view);
        view.DataContext = null;
    });
}
