using ClickTrail.Core.Editing;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>
/// Undo can always bring a removed step back with its screenshot, and what is kept for undo goes when the review is
/// done with a recording. A download stops with its window.
/// </summary>
public sealed class LetGoTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FileRecordingStore _store;
    private readonly WicPngEncoder _png = new();
    private readonly SessionEditor _editor;
    private readonly ReviewEditor _review;
    private readonly RecordingSession _session;

    public LetGoTests()
    {
        _store = new FileRecordingStore(_dir.Path);
        _editor = new SessionEditor(_store, _png, _png);
        _review = new ReviewEditor(_store);
        _session = new RecordingSession { StartedAt = DateTimeOffset.Now, IsSaved = true };
        _store.Create(_session);
        for (int n = 1; n <= 3; n++)
        {
            using var frame = CapturedFrame.Allocate(new PixelRect(0, 0, 40, 30));
            Array.Fill(frame.Pixels, (byte)(60 * n));
            using var s = _store.CreateScreenshot(_session.Id, n, out var rel);
            _png.EncodePng(frame, s);
            _session.Steps.Add(new RecordedStep { Number = n, Description = "step " + n, ScreenshotFile = rel, ScreenshotStatus = ScreenshotStatus.Captured, Timestamp = _session.StartedAt });
        }
        _store.Save(_session);
    }

    public void Dispose() => _dir.Dispose();

    private string FileOf(int step) => _store.ResolveScreenshot(_session.Id, _session.Steps[step - 1].ScreenshotFile)!;

    [Fact]
    public void A_step_removed_before_saving_comes_back_with_its_screenshot_on_undo()
    {
        var removed = FileOf(2);
        _review.Checkpoint(_session);
        Assert.True(_editor.RemoveStep(_session, 2));
        // Saving purges removed screenshots, but not one that undo can still bring back.
        Assert.Equal(0, _editor.PurgeRemovedScreenshots(_session, _review.FilesInHistory(_session)));
        Assert.True(File.Exists(removed));
        Assert.True(_review.Undo(_session));
        Assert.Equal(3, _session.Steps.Count);
        Assert.Equal(removed, FileOf(2));
        Assert.True(File.Exists(removed));
    }

    [Fact]
    public void Once_its_history_is_gone_a_removed_screenshot_is_purged()
    {
        var removed = FileOf(2);
        _review.Checkpoint(_session);
        Assert.True(_editor.RemoveStep(_session, 2));
        Assert.Equal(0, _editor.PurgeRemovedScreenshots(_session, _review.FilesInHistory(_session)));
        _review.ClearHistory(_session);
        Assert.Equal(1, _editor.PurgeRemovedScreenshots(_session, _review.FilesInHistory(_session)));
        Assert.False(File.Exists(removed));
    }

    [Fact]
    public void Forgetting_a_recording_drops_its_earlier_screenshot_versions_and_their_files()
    {
        Assert.True(_editor.EditImage(_session, 1, new ImageEdit(Array.Empty<ImageMark>(), Crop: new PixelRect(5, 5, 20, 15))));
        Assert.True(_editor.CanRevertImage(_session, 1));
        int before = Directory.GetFiles(_dir.Path, "*", SearchOption.AllDirectories).Length;
        _editor.Forget(_session);
        Assert.False(_editor.CanRevertImage(_session, 1));
        Assert.True(Directory.GetFiles(_dir.Path, "*", SearchOption.AllDirectories).Length < before, "the earlier version's file is still on disk");
        Assert.True(File.Exists(FileOf(1)));
    }

    private sealed class SlowVoices : IVoiceModel
    {
        public CancellationToken Token;
        public bool IsInstalled => false;
        public string SizeText => "330 MB";
        public async Task DownloadAsync(IProgress<double>? progress, CancellationToken ct)
        {
            Token = ct;
            await Task.Delay(Timeout.Infinite, ct);
        }
        public void Remove() { }
    }

    private sealed class Said : IMessageService
    {
        public List<string> All { get; } = new();
        public void ShowError(string message) => All.Add(message);
        public void ShowInformation(string message) => All.Add(message);
        public PromptResult AskYesNoCancel(string message) => PromptResult.Cancel;
        public bool AskYesNo(string message) => false;
    }

    [Fact]
    public async Task Closing_settings_stops_the_voice_download_quietly()
    {
        var voices = new SlowVoices();
        var said = new Said();
        var page = new SettingsViewModel(new InMemorySettingsService(), new FakeFiles(), said, voiceModel: voices);
        var download = page.VoicesDownload.DownloadAsync();
        Assert.False(download.IsCompleted);
        page.OnDialogClosed();
        await download.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(voices.Token.IsCancellationRequested);
        Assert.Empty(said.All);   // nobody is there to read a message about it
    }

    [Fact]
    public async Task Stopping_the_voice_download_with_settings_open_says_so()
    {
        var voices = new SlowVoices();
        var said = new Said();
        var page = new SettingsViewModel(new InMemorySettingsService(), new FakeFiles(), said, voiceModel: voices);
        var download = page.VoicesDownload.DownloadAsync();
        page.VoicesDownload.StopCommand.Execute();
        await download.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single(said.All);
    }
}
