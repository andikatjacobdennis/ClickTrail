using System.IO;
using System.Net;
using System.Net.Http;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Video;
using ClickTrail.Presentation.ViewModels;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>A model that is made up: the test says how far its download is, and how it ends.</summary>
internal sealed class FakeModel(string size = "466 MB") : ISpeechReader, IVoiceModel
{
    public readonly TaskCompletionSource Ends = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public IProgress<double>? Progress;
    public Exception? NotRemoved;
    public bool IsInstalled { get; set; }
    public string SizeText => size;
    public bool IsAvailable => IsInstalled;
    public bool Understands(string language) => true;
    public IReadOnlyList<TimedWord> Read(PcmAudio sound, CancellationToken ct) => Array.Empty<TimedWord>();
    public void Rest() { }

    public async Task DownloadAsync(IProgress<double>? progress, CancellationToken ct)
    {
        Progress = progress;
        await Ends.Task.WaitAsync(ct);
        IsInstalled = true;
    }

    public void Remove()
    {
        if (NotRemoved is not null) throw NotRemoved;
        IsInstalled = false;
    }
}

/// <summary>The rows of the settings for what is large and downloaded once: natural voices, and speech to text.</summary>
public sealed class ModelDownloadTests
{
    private readonly FakeMessages _told = new();
    private readonly FakeModel _voices = new("383 MB"), _speech = new();
    private readonly SettingsViewModel _page;
    public ModelDownloadTests() => _page = new SettingsViewModel(new InMemorySettingsService(), new FakeFiles(), _told, voiceModel: _voices, speech: _speech);

    private static string Can(ModelDownload row) =>
        string.Join(' ', new[] { ("download", row.DownloadCommand), ("stop", row.StopCommand), ("remove", row.RemoveCommand) }.Where(c => c.Item2.CanExecute()).Select(c => c.Item1));

    [Fact]
    public async Task Speech_to_text_is_downloaded_and_removed_in_its_own_row()
    {
        var row = _page.SpeechDownload;
        Assert.Equal(("Speech to text: not downloaded (466 MB, once).", "download"), (row.Status, Can(row)));
        var going = row.DownloadAsync();
        Assert.Equal(("Downloading speech to text…", "stop"), (row.Status, Can(row)));
        _speech.Progress!.Report(0.42);
        for (int i = 0; i < 200 && row.Status == "Downloading speech to text…"; i++) await Task.Delay(10);
        Assert.Matches("^Downloading speech to text… 42\\s?%$", row.Status);
        Assert.True(row.DownloadAsync().IsCompleted);   // one at a time
        // The voices have their own row.
        Assert.Equal(("Natural voices: not downloaded (383 MB, once).", "download"), (_page.VoicesDownload.Status, Can(_page.VoicesDownload)));
        _speech.Ends.SetResult();
        await going;
        Assert.Equal(("Speech to text is installed.", "remove"), (row.Status, Can(row)));

        _speech.NotRemoved = new IOException("It is in use.");
        row.RemoveCommand.Execute();
        Assert.Equal("Speech to text could not be removed: It is in use.", Assert.Single(_told.Errors));
        Assert.Equal("remove", Can(row));
        _speech.NotRemoved = null;
        row.RemoveCommand.Execute();
        Assert.Equal(("Speech to text: not downloaded (466 MB, once).", "download"), (row.Status, Can(row)));
        Assert.Empty(_told.Told);
    }

    private const string NoConnection = "Speech to text could not be downloaded. Check that this computer is connected to the internet, then select Download again.";

    [Theory]
    [InlineData("no connection", NoConnection)]
    [InlineData("it broke off", NoConnection)]
    [InlineData("it was closed", NoConnection)]
    [InlineData("the page is gone", "Speech to text could not be downloaded: 404")]
    [InlineData("no room", "Speech to text could not be downloaded: No room.")]
    [InlineData("damaged", "Speech to text could not be downloaded: Damaged.")]
    [InlineData("not allowed", "Speech to text could not be downloaded: Not allowed.")]
    public async Task What_went_wrong_is_told_with_what_to_do(string what, string says)
    {
        Exception wrong = what switch
        {
            "no connection" => new HttpRequestException("No such host is known."),
            "it broke off" => new HttpIOException(HttpRequestError.ResponseEnded, "The response ended prematurely."),
            "it was closed" => new IOException("Unable to read data.", new System.Net.Sockets.SocketException(10054)),
            "the page is gone" => new HttpRequestException("404", null, HttpStatusCode.NotFound),
            "no room" => new IOException("No room."),
            "damaged" => new InvalidDataException("Damaged."),
            _ => new UnauthorizedAccessException("Not allowed."),
        };
        var row = _page.SpeechDownload;
        var going = row.DownloadAsync();
        _speech.Ends.SetException(wrong);
        await going;
        Assert.Equal(says, Assert.Single(_told.Errors));
        Assert.Equal(("Speech to text: not downloaded (466 MB, once).", "download"), (row.Status, Can(row)));
    }

    [Fact]
    public async Task The_download_ends_quietly_with_the_window_and_can_be_begun_again()
    {
        var row = _page.SpeechDownload;
        var going = row.DownloadAsync();
        _page.OnDialogClosed();
        await going.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(_told.Told);
        Assert.Empty(_told.Errors);
        Assert.Equal("download", Can(row));
        _page.OnDialogOpened(new Prism.Services.Dialogs.DialogParameters());
        going = row.DownloadAsync();
        row.StopCommand.Execute();
        await going.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("The download was stopped. Nothing was kept.", Assert.Single(_told.Told));
    }
}
