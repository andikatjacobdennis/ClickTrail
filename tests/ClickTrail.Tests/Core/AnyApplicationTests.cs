using ClickTrail.Core.Model;
using ClickTrail.Core.Privacy;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Names for steps in web pages, older programs and screens without accessible names.</summary>
public sealed class AnyApplicationTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    [Theory]
    [InlineData("https://example.com/orders?id=42&token=abc#top", false, "https://example.com/orders")]
    [InlineData("https://example.com/orders?id=42#top", true, "https://example.com/orders?id=42#top")]
    [InlineData("example.com/help", false, "example.com/help")]
    [InlineData("intranet.local:8080/app", false, "intranet.local:8080/app")]
    [InlineData("how to reset a password", false, null)]   // a search being typed, not an address
    [InlineData("localhost", false, null)]
    [InlineData("", false, null)]
    public void Browser_addresses_are_kept_only_when_they_are_addresses(string value, bool full, string? expected) =>
        Assert.Equal(expected, ScreenText.CleanAddress(value, full));

    private static OcrLine Line(params (string Text, int X, int Y, int W)[] words) =>
        new(words.Select(w => new OcrWord(w.Text, new PixelRect(w.X, w.Y, w.W, 14))).ToList());

    [Fact]
    public void The_words_under_a_click_become_its_name()
    {
        var lines = new[]
        {
            Line(("File", 10, 10, 30), ("Edit", 60, 10, 30), ("View", 110, 10, 34)),   // menu bar: words far apart
            Line(("Save", 200, 100, 36), ("changes", 240, 100, 60)),                  // one caption
            Line(("Customer", 10, 300, 70), ("number", 84, 300, 60), ("and", 148, 300, 30), ("a", 182, 300, 8), ("very", 194, 300, 34),
                 ("long", 232, 300, 34), ("sentence", 270, 300, 70), ("that", 344, 300, 34), ("goes", 382, 300, 40), ("on", 426, 300, 20)),
        };
        Assert.Equal("Edit", ScreenText.NameAt(lines, new PixelPoint(70, 15)));
        Assert.Equal("Save changes", ScreenText.NameAt(lines, new PixelPoint(205, 104)));
        Assert.Equal("Save changes", ScreenText.NameAt(lines, new PixelPoint(220, 125)));   // just below the caption
        Assert.Equal("sentence", ScreenText.NameAt(lines, new PixelPoint(290, 305)));       // long text: just the word
        Assert.Null(ScreenText.NameAt(lines, new PixelPoint(600, 600)));                    // nothing near
    }

    [Theory]
    [InlineData("&Save", "Save")]
    [InlineData("Save && Close", "Save & Close")]
    [InlineData("  &OK  ", "OK")]
    [InlineData("", null)]
    public void Classic_captions_lose_their_access_key_markers(string raw, string? expected) =>
        Assert.Equal(expected, TargetNamePolicy.CleanCaption(raw));

    private sealed class FakeOcr : ITextRecognizer
    {
        public bool IsAvailable => true;
        public int Calls;
        public Task<IReadOnlyList<OcrLine>> RecognizeAsync(string imagePath, CancellationToken cancellationToken = default)
        {
            Calls++;
            IReadOnlyList<OcrLine> lines = new[] { Line(("Submit", 12, 14, 30)) };
            return Task.FromResult(lines);
        }
    }

    private sealed class NoNameInspector : IUiElementInspectionService
    {
        public string? Address;
        public bool AddressesOn;
        public List<bool> Business { get; } = new();
        public void ConfigureAddresses(bool read, bool full) => AddressesOn = read;
        public void AskBusinessPrograms(bool ask) => Business.Add(ask);
        public Task<UiElementInfo> InspectAtAsync(PixelPoint point, CancellationToken cancellationToken = default) =>
            Task.FromResult(new UiElementInfo(null, "pane", null, null, Address: Address, Transaction: Business is [.., true] ? "ZOR1 (ZORDERS\n0100)" : null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_transaction_of_a_business_program_is_kept_when_that_is_wanted(bool wanted)
    {
        var input = new FakeInputService();
        var settings = new InMemorySettingsService();
        Assert.False(settings.Current.Recording.AskBusinessPrograms);
        Assert.Empty(settings.TryUpdate(new RecorderSettings { Recording = new RecordingOptions { AskBusinessPrograms = wanted } }));
        var inspector = new NoNameInspector();
        var store = new FileRecordingStore(_dir.Path);
        var service = new RecordingService(input, new FakeWindows(), inspector, new FakeCapture(), new FakeEncoder(), store, settings, new FakeClock());
        try
        {
            await service.StartAsync();
            Assert.Equal(new[] { wanted }, inspector.Business);
            input.Current.RightClick(x: 20, y: 18);
            var session = await service.StopAsync();
            // Said once at the beginning and once at the end, when nothing of the program is needed any more.
            Assert.Equal(new[] { wanted, false }, inspector.Business);
            var step = Assert.Single(session.Steps);
            string? expected = wanted ? "ZOR1 (ZORDERS 0100)" : null;
            Assert.Equal(expected, step.Transaction);
            Assert.Equal(expected, StepDetails.For(step, session.StartedAt).SingleOrDefault(d => d.Label == "Transaction").Value);
            // It is still there when the recording is opened again.
            Assert.Equal(expected, Assert.Single(store.Load(session.Id)!.Steps).Transaction);
        }
        finally
        {
            await service.ShutdownAsync();
        }
    }

    [Fact]
    public async Task A_click_on_an_unnamed_element_is_named_from_the_screen_and_browsers_add_the_address()
    {
        var input = new FakeInputService();
        var settings = new InMemorySettingsService();
        Assert.Empty(settings.TryUpdate(new RecorderSettings { Recording = new RecordingOptions { PageAddresses = true } }));
        var inspector = new NoNameInspector { Address = "https://example.com/orders" };
        var ocr = new FakeOcr();
        var service = new RecordingService(input, new FakeWindows(), inspector, new FakeCapture(), new ClickTrail.Windows.WicPngEncoder(),
            new FileRecordingStore(_dir.Path), settings, new FakeClock(), textRecognizer: ocr);
        try
        {
            await service.StartAsync();
            Assert.True(inspector.AddressesOn);
            input.Current.RightClick(x: 20, y: 18);
            var session = await service.StopAsync();
            var step = Assert.Single(session.Steps);
            Assert.Equal("Submit", step.TargetName);
            Assert.Contains("read from the screen", step.InspectionNote);
            Assert.Contains("“Submit”", step.Description);
            Assert.Equal("https://example.com/orders", step.PageAddress);
            Assert.Contains(StepDetails.For(step, session.StartedAt), d => d.Label == "Page");
            Assert.Equal(1, ocr.Calls);
        }
        finally
        {
            await service.ShutdownAsync();
        }

        // Turned off: nothing is read from the screen.
        Assert.Empty(settings.TryUpdate(new RecorderSettings { Recording = new RecordingOptions { ReadNamesFromScreen = false } }));
        var quiet = new RecordingService(input, new FakeWindows(), new NoNameInspector(), new FakeCapture(), new ClickTrail.Windows.WicPngEncoder(),
            new FileRecordingStore(Path.Combine(_dir.Path, "b")), settings, new FakeClock(), textRecognizer: ocr);
        try
        {
            await quiet.StartAsync();
            input.Current.RightClick(x: 20, y: 18);
            var session = await quiet.StopAsync();
            Assert.Null(Assert.Single(session.Steps).TargetName);
            Assert.Equal(1, ocr.Calls);
        }
        finally
        {
            await quiet.ShutdownAsync();
        }
    }
}
