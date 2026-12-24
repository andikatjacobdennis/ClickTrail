using ClickTrail.Core.Imaging;
using ClickTrail.Core.Input;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Tests.Presentation;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Fields to black out by name: how a line is read, what it means, and which place on the screen that is.</summary>
public sealed class HiddenFieldTests
{
    [Theory]
    [InlineData("Card number", null, "Card number")]
    [InlineData("Card number:", null, "Card number")]
    [InlineData("orders: Card number", "orders", "Card number")]
    [InlineData("Order Desk.exe: Card number", "order desk", "Card number")]
    [InlineData("Bank account: main", null, "Bank account main")]    // more than one word before the colon: no program
    [InlineData("*: Account: main", null, "Account main")]
    [InlineData("  Account   * ", null, "Account *")]
    [InlineData("* number", null, "* number")]
    [InlineData("&Name", null, "Name")]
    public void A_line_names_a_field_and_perhaps_a_program(string line, string? program, string name)
    {
        var h = HiddenControl.Parse(line)!;
        Assert.Equal((program, name), (h.Program, h.Name));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("*")]
    [InlineData("orders: *")]
    [InlineData(null)]
    public void A_line_that_would_mean_everything_or_nothing_names_no_field(string? line)
    {
        Assert.Null(HiddenControl.Parse(line));
        if (line is not null) Assert.NotEmpty(new PrivacyOptions { HiddenControls = new[] { line } }.Validate());
    }

    [Theory]
    [InlineData("Card number", "card NUMBER:", true)]
    [InlineData("Card number", "* Card number", true)]       // the mark of a field that must be filled in
    [InlineData("Card number", "Card  number *", true)]
    [InlineData("Card number", "&Card number", true)]
    [InlineData("Card number", "Card number 2", false)]
    [InlineData("Account *", "Account 4417", true)]
    [InlineData("Account *", "Account: 4417", true)]
    [InlineData("Account *", "Account", true)]
    [InlineData("Account *", "Accountant", false)]
    [InlineData("Account*", "Accountant", true)]
    [InlineData("* number", "Card number", true)]
    [InlineData("* number", "Card numbers", false)]
    [InlineData("C*d*r", "Card number", true)]
    [InlineData("Terms & Conditions", "Terms & conditions", true)]
    [InlineData("Card number", "", false)]
    [InlineData("Card number", null, false)]
    public void Names_are_compared_as_people_read_them(string line, string? name, bool fits) => Assert.Equal(fits, HiddenControl.Parse(line)!.Fits(name));

    [Fact]
    public void An_id_and_the_program_count_too()
    {
        var h = HiddenControl.Parse("orders: txtCard")!;
        Assert.True(h.Fits("Something else", "TXTCARD"));
        Assert.True(h.IsIn("Orders.exe"));
        Assert.False(h.IsIn("mail.exe"));
        Assert.False(h.IsIn(null));
        Assert.True(HiddenControl.Parse("txtCard")!.IsIn("anything"));
        Assert.Equal("Account …", HiddenControl.Parse("Account *")!.Shown);
    }

    private static readonly PixelRect Window = new(0, 0, 1000, 800);
    private static ScreenControl Label(string text, int x, int y, int w = 90, int h = 16) => new(new PixelRect(x, y, w, h), ControlRole.Label, text);
    private static ScreenControl Field(int x, int y, int w = 200, int h = 24, string? name = null) => new(new PixelRect(x, y, w, h), ControlRole.Field, name);
    private static List<PixelRect> Find(string line, params ScreenControl[] controls) => FieldPlaces.Find(controls, new[] { HiddenControl.Parse(line)! }, Window);

    [Fact]
    public void A_field_that_has_the_name_itself_is_the_place()
    {
        Assert.Equal(new[] { new PixelRect(120, 20, 200, 24) }, Find("Card number", Label("Card number:", 20, 24), Field(120, 20, name: "Card number:"), Field(120, 60, name: "Expiry")));
        // A group with the name is hidden with everything in it; what lies in it is not counted again.
        Assert.Equal(new[] { new PixelRect(10, 10, 400, 200) },
            Find("Payment", new ScreenControl(new PixelRect(10, 10, 400, 200), ControlRole.Other, "Payment"), new ScreenControl(new PixelRect(20, 30, 100, 20), ControlRole.Field, "payment")));
        // Only what is inside the window.
        Assert.Equal(new[] { new PixelRect(900, 20, 100, 24) }, Find("Note", Field(900, 20, name: "Note")));
        Assert.Empty(Find("Note", Field(1200, 20, name: "Note")));
    }

    [Fact]
    public void A_label_means_the_field_after_it_or_under_it()
    {
        // Labels in one column, fields in another, far away.
        var form = new[] { Label("Name:", 20, 24), Label("Card number:", 20, 64), Label("Expiry:", 20, 104), Field(320, 20), Field(320, 60), Field(320, 100) };
        Assert.Equal(new[] { new PixelRect(320, 60, 200, 24) }, Find("Card number", form));
        // Labels above their fields, two next to each other.
        var above = new[] { Label("Card number", 20, 20), Label("Expiry", 300, 20), Field(20, 40), Field(300, 40), Field(20, 100) };
        Assert.Equal(new[] { new PixelRect(20, 40, 200, 24) }, Find("Card number", above));
        Assert.Equal(new[] { new PixelRect(300, 40, 200, 24) }, Find("Expiry", above));
        // Two fields on one line, each after its label.
        var line = new[] { Label("From", 20, 24, 40), Field(70, 20, 100), Label("To", 200, 24, 30), Field(240, 20, 100) };
        Assert.Equal(new[] { new PixelRect(70, 20, 100, 24) }, Find("From", line));
        Assert.Equal(new[] { new PixelRect(240, 20, 100, 24) }, Find("To", line));
        // Writing from right to left: the field is on the left.
        Assert.Equal(new[] { new PixelRect(100, 20, 200, 24) }, Find("Karte", Label("Karte", 320, 24), Field(100, 20)));
        // The page that holds everything is no field of the label.
        Assert.Equal(new[] { new PixelRect(20, 24, 90, 16) }, Find("Secret", Label("Secret", 20, 24), new ScreenControl(Window, ControlRole.Field, "Page")));
        // A tall box beside its label.
        Assert.Equal(new[] { new PixelRect(120, 20, 300, 120) }, Find("Notes", Label("Notes", 20, 24), Field(120, 20, 300, 120), Field(20, 160)));
    }

    [Fact]
    public void A_value_written_as_text_is_found_after_its_label()
    {
        Assert.Equal(new[] { new PixelRect(130, 24, 90, 16) }, Find("Card number", Label("Card number:", 20, 24), Label("4417 1234", 130, 24), Label("Expiry:", 20, 50), Label("12/30", 130, 50)));
        // The next label with a colon is no value: then the text itself is hidden, which is where the name was found.
        Assert.Equal(new[] { new PixelRect(20, 24, 90, 16) }, Find("Card number", Label("Card number:", 20, 24), Label("Expiry:", 130, 24)));
        // With a star, the text may hold the value itself.
        Assert.Equal(new[] { new PixelRect(20, 24, 90, 16) }, Find("Card *", Label("Card 4417", 20, 24)));
        Assert.Equal(2, Find("Card *", Label("Card 4417", 20, 24), Field(120, 20)).Count);
    }

    [Fact]
    public void Only_what_no_other_window_covers_is_seen()
    {
        VisibleWindow At(int x, int y, int w, int h, bool covers = true, int corner = 0) => new(new PixelRect(x, y, w, h), "a.exe") { Covers = covers, Corner = corner };
        int Area(IEnumerable<PixelRect> parts) => parts.Sum(p => p.Width * p.Height);
        var behind = new PixelRect(0, 0, 100, 100);
        Assert.Equal(new[] { behind }, RecordingScope.Seen(behind, 0, new[] { At(0, 0, 100, 100) }));
        Assert.Empty(RecordingScope.Seen(behind, 1, new[] { At(-10, -10, 200, 200), At(0, 0, 100, 100) }));
        Assert.Equal(10_000 - 2_500, Area(RecordingScope.Seen(behind, 1, new[] { At(50, 50, 100, 100), At(0, 0, 100, 100) })));
        Assert.Equal(10_000 - 400, Area(RecordingScope.Seen(behind, 1, new[] { At(40, 40, 20, 20), At(0, 0, 100, 100) })));
        // One that can be seen through covers nothing, and round corners leave a little.
        Assert.Equal(10_000, Area(RecordingScope.Seen(behind, 1, new[] { At(0, 0, 100, 100, covers: false), At(0, 0, 100, 100) })));
        Assert.Equal(4 * 25, Area(RecordingScope.Seen(behind, 1, new[] { At(0, 0, 100, 100, corner: 5), At(0, 0, 100, 100) })));
        // The parts never overlap, whatever lies over them.
        var random = new Random(4);
        for (int k = 0; k < 200; k++)
        {
            var windows = Enumerable.Range(0, 5).Select(_ => At(random.Next(-20, 90), random.Next(-20, 90), random.Next(5, 60), random.Next(5, 60), random.Next(4) > 0, random.Next(6))).ToList();
            var parts = RecordingScope.Seen(behind, windows.Count, windows);
            for (int y = 0; y < 100; y += 3)
                for (int x = 0; x < 100; x += 3)
                {
                    var p = new PixelPoint(x, y);
                    bool covered = windows.Any(w => w.Covers && w.Bounds.Contains(p) && !InCorner(w, p));
                    Assert.Equal(covered ? 0 : 1, parts.Count(q => q.Contains(p)));
                }
        }

        static bool InCorner(VisibleWindow w, PixelPoint p)
        {
            var b = w.Bounds;
            int c = Math.Min(w.Corner, Math.Min(b.Width, b.Height) / 2);
            return (p.X < b.X + c || p.X >= b.Right - c) && (p.Y < b.Y + c || p.Y >= b.Bottom - c);
        }
    }

    [Fact]
    public void A_program_behind_another_window_is_black_only_where_it_shows()
    {
        using var frame = CapturedFrame.Allocate(new PixelRect(0, 0, 100, 100));
        Array.Fill(frame.Pixels, (byte)255);
        var windows = new[]
        {
            new VisibleWindow(new PixelRect(0, 0, 100, 60), "editor.exe") { Covers = true },
            new VisibleWindow(new PixelRect(0, 0, 100, 100), "mail.exe") { Covers = true },
            new VisibleWindow(new PixelRect(10, 10, 20, 20), "mail.exe") { Covers = true },   // wholly behind the first
        };
        Assert.Equal(1, RecordingScope.Mask(frame, new RecordingOptions { MaskedApps = new[] { "mail" } }, windows));
        Assert.Equal(255, frame.Pixels[59 * frame.Stride + 40]);
        Assert.Equal(0, frame.Pixels[60 * frame.Stride + 40]);
    }
}

/// <summary>What is blacked out in the screenshots of a recording, with a finder that says what the test wants.</summary>
public sealed class ScreenHidingTests : IDisposable
{
    private sealed class Finder : IFieldFinder
    {
        public Func<FieldSearch, Task> Do { get; set; } = s => { foreach (var w in s.Windows) s.Report(w, Array.Empty<FoundField>()); return Task.CompletedTask; };
        public List<FieldSearch> Asked { get; } = new();
        public Task FindAsync(FieldSearch search)
        {
            lock (Asked) Asked.Add(search);
            return Do(search);
        }
    }

    /// <summary>Keeps the pictures, to look at what is black.</summary>
    private sealed class Pictures : IImageEncoder
    {
        public List<(byte[] Pixels, int Stride)> All { get; } = new();
        public void EncodePng(CapturedFrame frame, Stream destination)
        {
            lock (All) All.Add(((byte[])frame.Pixels.Clone(), frame.Stride));
            destination.Write(new byte[] { 1, 2, 3 });
        }
        public bool Black(int picture, int x, int y) => All[picture].Pixels.AsSpan(y * All[picture].Stride + x * 4, 3).SequenceEqual(new byte[3]);
    }

    private readonly FakeInputService _input = new();
    private readonly FakeInspector _inspector = new();
    private readonly FakeWindows _windows = new();
    private readonly FakeCapture _capture = new() { Handler = _ => new CaptureResult(White(), null) };
    private readonly Finder _finder = new();
    private readonly Pictures _pictures = new();
    private readonly TempDir _dir = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly RecordingService _service;
    private readonly SemaphoreSlim _steps = new(0);

    public ScreenHidingTests()
    {
        _service = new RecordingService(_input, _windows, _inspector, _capture, _pictures, new FileRecordingStore(_dir.Path), _settings, new FakeClock(), fieldFinder: _finder);
        _service.StepRecorded += (_, _) => _steps.Release();
        _windows.Visible.Add(new VisibleWindow(new PixelRect(0, 0, 64, 48), "editor.exe") { Handle = 1, Covers = true });
        _inspector.Handler = _ => Task.FromResult(UiElementInfo.Unavailable("nothing here"));
    }

    public void Dispose()
    {
        _service.ShutdownAsync().Wait(5000);
        _dir.Dispose();
    }

    private static CapturedFrame White()
    {
        var frame = FakeCapture.NewFrame();
        Array.Fill(frame.Pixels, (byte)255);
        return frame;
    }

    private void Use(PrivacyOptions privacy, params string[] masked) =>
        Assert.Empty(_settings.TryUpdate(new RecorderSettings { Privacy = privacy, Recording = new RecordingOptions { MaskedApps = masked } }));

    private static Func<FieldSearch, Task> Shows(params FoundField[] fields) => s =>
    {
        foreach (var w in s.Windows) s.Report(w, fields.Where(f => f.Window == w.Handle));
        return Task.CompletedTask;
    };

    private async Task<RecordedStep> Click(int x = 60, int y = 44)
    {
        await _service.StartAsync();
        _input.Current.RightClick(x: x, y: y);
        Assert.True(await _steps.WaitAsync(TimeSpan.FromSeconds(10)));
        return Assert.Single((await _service.StopAsync()).Steps);
    }

    [Fact]
    public async Task A_password_field_is_black_on_every_screenshot_not_only_when_it_is_clicked()
    {
        _finder.Do = Shows(new FoundField(new PixelRect(5, 5, 20, 10), true, 1));
        var step = await Click();
        Assert.Equal((1, "password field"), (step.RedactedAreas, step.HiddenWhat));
        Assert.True(_pictures.Black(0, 5, 5));
        Assert.True(_pictures.Black(0, 24, 14));
        Assert.False(_pictures.Black(0, 25, 15));
        Assert.Null(_finder.Asked.Single().Names.FirstOrDefault());
        // Clicked as well as found: one place.
        _inspector.Handler = _ => Task.FromResult(new UiElementInfo(null, "edit", new PixelRect(5, 5, 20, 10), null, IsPassword: true));
        _service.CloseSession(true);
        Assert.Equal(1, (await Click(10, 10)).RedactedAreas);
        // Turned off: nothing is even looked for.
        Use(new PrivacyOptions { HidePasswordFields = false });
        _finder.Asked.Clear();
        _service.CloseSession(true);
        Assert.Equal(0, (await Click(10, 10)).RedactedAreas);
        Assert.Empty(_finder.Asked);
    }

    [Fact]
    public async Task Keys_and_comments_have_their_fields_blacked_out_too()
    {
        Use(new PrivacyOptions { HiddenControls = new[] { "Card number" } });
        _finder.Do = Shows(new FoundField(new PixelRect(5, 5, 20, 10), false, 1));
        await _service.StartAsync();
        foreach (var (kind, vk) in new[] { (RawInputKind.KeyDown, 0xA2), (RawInputKind.KeyDown, 0x53), (RawInputKind.KeyUp, 0x53), (RawInputKind.KeyUp, 0xA2) }) _input.Current.Send(kind, vk: vk);
        Assert.True(await _steps.WaitAsync(TimeSpan.FromSeconds(10)));
        await _service.AddCommentAsync(new CommentInput("Look here", null, White(), null, 0));
        Assert.True(await _steps.WaitAsync(TimeSpan.FromSeconds(10)));
        // Noted when the picture was taken: what the screen shows later no longer matters.
        var notes = _service.Hiding.Begin();
        _service.Hiding.Taken(notes);
        _finder.Do = Shows();
        _windows.Visible.Clear();
        await _service.AddCommentAsync(new CommentInput("And here", null, White(), null, 0, Notes: notes));
        Assert.True(await _steps.WaitAsync(TimeSpan.FromSeconds(10)));
        var steps = (await _service.StopAsync()).Steps;
        Assert.Equal(3, steps.Count);
        Assert.All(steps, s => Assert.Equal((1, "field from your list"), (s.RedactedAreas, s.HiddenWhat)));
        for (int i = 0; i < 3; i++) Assert.True(_pictures.Black(i, 6, 6) && !_pictures.Black(i, 40, 6));
    }

    [Fact]
    public async Task A_window_that_could_not_be_looked_into_is_black_as_a_whole_but_only_for_fields_from_the_list()
    {
        _finder.Do = _ => Task.CompletedTask;   // too busy: nothing is reported
        var step = await Click();
        Assert.Equal(0, step.RedactedAreas);
        Assert.Equal("nothing here", step.InspectionNote);

        Use(new PrivacyOptions { HiddenControls = new[] { "Card number" } });
        _service.CloseSession(true);
        step = await Click();
        Assert.Equal((1, "window that could not be checked"), (step.RedactedAreas, step.HiddenWhat));
        Assert.Contains("could not be looked into in time", step.InspectionNote);
        Assert.True(_pictures.Black(1, 2, 2) && _pictures.Black(1, 63, 2) && _pictures.Black(1, 2, 47));

        // Only the windows of the program that is named.
        Use(new PrivacyOptions { HiddenControls = new[] { "orders: Card number" } });
        _service.CloseSession(true);
        Assert.Equal(0, (await Click()).RedactedAreas);
        // Behind another window only its visible part is black, and one in front is not.
        _windows.Visible.Add(new VisibleWindow(new PixelRect(0, 0, 200, 200), "orders.exe") { Handle = 2, Covers = true });
        _windows.Visible[0] = _windows.Visible[0] with { Bounds = new PixelRect(0, 0, 64, 30) };
        _service.CloseSession(true);
        step = await Click();
        Assert.Equal(1, step.RedactedAreas);
        Assert.True(!_pictures.Black(3, 10, 29) && _pictures.Black(3, 10, 30));
    }

    [Fact]
    public async Task A_field_that_went_away_with_the_click_is_still_black()
    {
        Use(new PrivacyOptions { HiddenControls = new[] { "Card number" } });
        _finder.Do = Shows(new FoundField(new PixelRect(5, 5, 20, 10), false, 1));
        await _service.StartAsync();
        // The look before the click, which goes on by itself while steps are recorded.
        for (int i = 0; i < 500 && Asked() == 0; i++) await Task.Delay(10);
        Assert.True(Asked() > 0);
        await Task.Delay(50);
        _windows.Visible[0] = _windows.Visible[0] with { Bounds = new PixelRect(3, 2, 64, 48) };   // moved a little meanwhile
        _finder.Do = Shows();
        _input.Current.RightClick(x: 60, y: 44);
        Assert.True(await _steps.WaitAsync(TimeSpan.FromSeconds(10)));
        var step = Assert.Single((await _service.StopAsync()).Steps);
        Assert.Equal(1, step.RedactedAreas);
        Assert.True(_pictures.Black(0, 8, 7) && !_pictures.Black(0, 7, 7));
        int Asked() { lock (_finder.Asked) return _finder.Asked.Count; }
    }

    [Fact]
    public async Task A_name_found_with_a_star_does_not_tell_what_the_star_stands_for()
    {
        Use(new PrivacyOptions { HiddenControls = new[] { "Account *" } });
        _inspector.Handler = _ => Task.FromResult(new UiElementInfo("Account 4417", "list item", new PixelRect(5, 5, 30, 10), null, Path: "Accounts › Account 4417"));
        var step = await Click(10, 10);
        Assert.Equal(("Account …", "Accounts › Account …"), (step.TargetName, step.TargetPath));
        Assert.DoesNotContain("4417", step.Description);
        Assert.Equal((1, "field from your list"), (step.RedactedAreas, step.HiddenWhat));   // though the finder found nothing
        Assert.True(_pictures.Black(0, 20, 10));   // inside the frame that is drawn round it
    }

    [Fact]
    public async Task Windows_and_fields_are_counted_together_and_a_window_that_closes_is_covered()
    {
        Use(new PrivacyOptions(), "mail");
        _windows.Visible.Insert(0, new VisibleWindow(new PixelRect(0, 0, 10, 10), "mail.exe") { Handle = 7, Covers = true });
        _capture.Handler = _ => { _windows.Visible.RemoveAt(0); return new CaptureResult(White(), null); };   // gone right after the picture
        _finder.Do = Shows(new FoundField(new PixelRect(30, 30, 10, 10), true, 1));
        var step = await Click();
        Assert.Equal((2, "window of a blacked-out program, password field"), (step.RedactedAreas, step.HiddenWhat));
        Assert.True(_pictures.Black(0, 5, 5) && _pictures.Black(0, 35, 35) && !_pictures.Black(0, 20, 20));
    }

    [Fact]
    public async Task Pictures_taken_apart_from_a_recording_are_covered_as_well()
    {
        Use(new PrivacyOptions { HiddenControls = new[] { "Card number" } }, "mail");
        _windows.Visible.Insert(0, new VisibleWindow(new PixelRect(0, 0, 10, 10), "mail.exe") { Handle = 7, Covers = true });
        _finder.Do = Shows(new FoundField(new PixelRect(30, 30, 10, 10), false, 1));
        var notes = _service.Hiding.Begin();
        using var frame = White();
        _service.Hiding.Taken(notes, frame.Bounds);
        var hidden = await _service.Hiding.HideAsync(frame, notes);
        Assert.Equal(2, hidden.Places);
        Assert.Equal(new[] { "window of a blacked-out program", "field from your list" }, hidden.Kinds);
        Assert.Equal(0, frame.Pixels[5 * frame.Stride + 20]);
        Assert.Equal(0, frame.Pixels[35 * frame.Stride + 35 * 4]);
    }

    [Fact]
    public void The_list_is_part_of_the_settings_and_of_an_organisations_rules()
    {
        var mine = new PrivacyOptions { HiddenControls = new[] { "Card number", "orders: Limit" } };
        Assert.Empty(mine.Validate());
        Assert.NotEqual(PrivacyOptions.Defaults, mine);
        Assert.Equal(2, mine.Fields.Count);
        Assert.Single((mine with { HiddenControls = new[] { "Name" } }).Fields);
        Assert.NotEmpty(new PrivacyOptions { HiddenControls = Enumerable.Range(0, 101).Select(i => "Field " + i).ToList() }.Validate());
        Assert.NotEmpty(new PrivacyOptions { HiddenControls = new[] { new string('a', 201) } }.Validate());

        var policy = new OrganizationPolicy { HiddenControls = new[] { "Customer number" } };
        Assert.True(policy.IsManaged);
        var ruled = policy.Enforce(new RecorderSettings { Privacy = mine });
        Assert.Equal(new[] { "Customer number", "Card number", "orders: Limit" }, ruled.Privacy!.HiddenControls);
        Assert.Equal(mine.HiddenControls, policy.UserPart(ruled, new RecorderSettings { Privacy = mine }).Privacy!.HiddenControls);
        Assert.Contains(policy.Describe(), d => d.Contains("1 field is always blacked out"));

        var json = System.Text.Json.JsonSerializer.Serialize(mine);
        Assert.DoesNotContain("Fields\":[{", json);
        Assert.Equal(mine, System.Text.Json.JsonSerializer.Deserialize<PrivacyOptions>(json));
    }
}

/// <summary>The finder in a real window, and the screen's picture with places that must be black.</summary>
public sealed class FieldFinderTests
{
    [Fact]
    public void Finds_fields_in_a_real_window_by_name_label_and_id_and_leaves_the_rest() => StaTest.Run(() =>
    {
        var grid = new System.Windows.Controls.Canvas();
        T Put<T>(T element, double x, double y, double w, double h) where T : System.Windows.FrameworkElement
        {
            System.Windows.Controls.Canvas.SetLeft(element, x);
            System.Windows.Controls.Canvas.SetTop(element, y);
            (element.Width, element.Height) = (w, h);
            grid.Children.Add(element);
            return element;
        }
        Put(new System.Windows.Controls.TextBlock { Text = "Card number:" }, 10, 14, 100, 18);
        var card = Put(new System.Windows.Controls.TextBox { Text = "4417 1234" }, 120, 10, 160, 24);             // no name of its own
        var limit = Put(new System.Windows.Controls.TextBox { Text = "900" }, 120, 50, 160, 24);
        System.Windows.Automation.AutomationProperties.SetName(limit, "Credit limit");
        var secret = Put(new System.Windows.Controls.PasswordBox { Password = "abc" }, 120, 90, 160, 24);
        var other = Put(new System.Windows.Controls.TextBox { Text = "open" }, 120, 130, 160, 24);
        System.Windows.Automation.AutomationProperties.SetAutomationId(other, "txtRemark");
        var away = Put(new System.Windows.Controls.TextBox { Text = "gone", Visibility = System.Windows.Visibility.Collapsed }, 120, 170, 160, 24);
        System.Windows.Automation.AutomationProperties.SetName(away, "Credit limit");
        var window = new System.Windows.Window { Title = "Order Desk", Width = 420, Height = 300, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false, Content = grid };
        var clear = new System.Windows.Window { Width = 100, Height = 100, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false, WindowStyle = System.Windows.WindowStyle.None, AllowsTransparency = true };
        using var finder = new FieldFinder();
        try
        {
            window.Show();
            clear.Show();
            var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            Assert.True(Win32WindowInfoService.Covers(handle));
            Assert.False(Win32WindowInfoService.Covers(new System.Windows.Interop.WindowInteropHelper(clear).Handle));

            var seen = new VisibleWindow(new PixelRect(-40000, -2000, 40000, 8000), "orders.exe") { Handle = handle.ToInt64() };
            FieldSearch Look(bool passwords, params string[] names)
            {
                var search = new FieldSearch { Windows = new[] { seen }, Passwords = passwords, Names = HiddenControl.ParseAll(names) };
                Wait(finder.FindAsync(search));
                Assert.Contains(seen.Handle, search.Known().Seen);
                return search;
            }
            PixelRect PlaceOf(System.Windows.FrameworkElement e)
            {
                System.Windows.Point a = e.PointToScreen(new(0, 0)), b = e.PointToScreen(new(e.ActualWidth, e.ActualHeight));
                return new PixelRect((int)Math.Floor(a.X), (int)Math.Floor(a.Y), (int)Math.Ceiling(b.X - a.X), (int)Math.Ceiling(b.Y - a.Y));
            }
            void Same(System.Windows.FrameworkElement e, FoundField f)
            {
                var p = PlaceOf(e);
                Assert.InRange(f.Place.X, p.X - 2, p.X + 2);
                Assert.InRange(f.Place.Y, p.Y - 2, p.Y + 2);
                Assert.InRange(f.Place.Width, p.Width - 2, p.Width + 3);
                Assert.InRange(f.Place.Height, p.Height - 2, p.Height + 3);
            }

            var password = Assert.Single(Look(true).Known().Fields);
            Assert.True(password.IsPassword);
            Same(secret, password);
            Same(card, Assert.Single(Look(false, "Card number").Known().Fields));
            Same(limit, Assert.Single(Look(false, "credit LIMIT").Known().Fields));   // not the one that is not shown
            Same(other, Assert.Single(Look(false, "orders: txtRemark").Known().Fields));
            Assert.Empty(Look(false, "Nothing like it").Known().Fields);
            Assert.Equal(3, Look(true, "Credit limit", "Card number").Known().Fields.Count);
            // For another program there is nothing to look for, so nothing is said about the window either.
            var elsewhere = new FieldSearch { Windows = new[] { seen }, Names = HiddenControl.ParseAll(new[] { "mail: Card number" }) };
            Wait(finder.FindAsync(elsewhere));
            Assert.Empty(elsewhere.Known().Seen);
        }
        finally { window.Close(); clear.Close(); }

        static void Wait(Task task)
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            task.ContinueWith(_ => frame.Continue = false);
            var late = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            late.Tick += (_, _) => frame.Continue = false;
            late.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            late.Stop();
            Assert.True(task.IsCompleted);
        }
    });

    [Fact]
    public void Places_that_must_not_be_seen_are_black_in_the_pictures_of_a_screen_video()
    {
        var area = new PixelRect(0, 0, 320, 240);
        bool Black(byte[] frame, int width, int height, PixelRect place)
        {
            for (int y = place.Y; y < place.Bottom; y++)
                for (int x = place.X; x < place.Right; x++)
                    if (!frame.AsSpan(((height - 1 - y) * width + x) * 4, 3).SequenceEqual(new byte[3])) return false;   // rows bottom first
            return true;
        }
        int asked = 0;
        // It moves between the two looks: both places are black.
        using (var same = new ScreenVideoRecorder.GdiFrameGrabber(area, 320, 240, cursor: false, () => new[] { ++asked == 1 ? new PixelRect(100, 50, 60, 40) : new PixelRect(200, 50, 60, 40) }))
        {
            var frame = same.Grab();
            Assert.Equal(2, asked);
            Assert.True(Black(frame, 320, 240, new PixelRect(100, 50, 60, 40)));
            Assert.True(Black(frame, 320, 240, new PixelRect(200, 50, 60, 40)));
        }
        using (var small = new ScreenVideoRecorder.GdiFrameGrabber(area, 160, 120, cursor: false, () => new[] { new PixelRect(101, 51, 60, 40), new PixelRect(5000, 5000, 10, 10) }))
            Assert.True(Black(small.Grab(), 160, 120, new PixelRect(49, 24, 33, 23)));   // with the pixels that are mixed from it
        using (var fails = new ScreenVideoRecorder.GdiFrameGrabber(area, 160, 120, cursor: false, () => throw new InvalidOperationException("no list")))
            Assert.True(Black(fails.Grab(), 160, 120, new PixelRect(0, 0, 160, 120)));   // when it cannot be told where they are, nothing is shown
    }
}
