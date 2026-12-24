using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Privacy;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Settings;
using ClickTrail.Core.State;
using ClickTrail.Core.Storage;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Tests.Export;
using ClickTrail.Tests.Presentation;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Finding private information in text and screenshots, and hiding it.</summary>
public sealed class SensitiveTextTests
{
    [Theory]
    [InlineData("Contact someone@example.com today", SensitiveKind.Email, "someone@example.com")]
    [InlineData("Call +44 20 7946 0958 please", SensitiveKind.Phone, "+44 20 7946 0958")]
    [InlineData("server at 192.168.10.25 is down", SensitiveKind.IpAddress, "192.168.10.25")]
    [InlineData("id 3f2504e0-4f89-11d3-9a0c-0305e82c3301 here", SensitiveKind.Identifier, "3f2504e0-4f89-11d3-9a0c-0305e82c3301")]
    [InlineData("Pay to GB82 WEST 1234 5698 7654 32 now", SensitiveKind.BankAccount, "GB82 WEST 1234 5698 7654 32")]
    [InlineData("card 4111 1111 1111 1111 exp", SensitiveKind.CardNumber, "4111 1111 1111 1111")]
    [InlineData("pay with 4111111111111111.", SensitiveKind.CardNumber, "4111111111111111")]
    [InlineData("key AKIAIOSFODNN7EXAMPLE used", SensitiveKind.ApiKey, "AKIAIOSFODNN7EXAMPLE")]
    [InlineData("Token: 9f86d081884c7d659a2feaa0c55ad015", SensitiveKind.ApiKey, "Token: 9f86d081884c7d659a2feaa0c55ad015")]
    [InlineData("api_key=Zt4kQ9mB2xLw7rPa", SensitiveKind.ApiKey, "api_key=Zt4kQ9mB2xLw7rPa")]
    [InlineData("use sk-test-4eC39HqLyjWDarjtT1zdp7dc ok", SensitiveKind.ApiKey, "sk-test-4eC39HqLyjWDarjtT1zdp7dc")]
    [InlineData("Server=db;User Id=sa;Password=Hunter2x;", SensitiveKind.ConnectionSecret, "Password=Hunter2x")]
    [InlineData("https://files.example.com/a.zip?sv=2020&sig=AbCdEfGhIjKlMnOpQrSt%2B12 end", SensitiveKind.SignedLink, "&sig=AbCdEfGhIjKlMnOpQrSt%2B12")]
    [InlineData("token eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U", SensitiveKind.AccessToken,
        "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U")]
    public void Finds_private_information(string text, SensitiveKind kind, string expected)
    {
        var findings = SensitiveText.Find(text);
        Assert.Contains(findings, f => f.Kind == kind && text.Substring(f.Start, f.Length) == expected);
    }

    [Theory]
    [InlineData("Windows 10.0.26200 build")]
    [InlineData("Saved on 2026-11-28 at 10:30:00")]
    [InlineData("Screen 1920 × 1080, step 12 of 40")]
    [InlineData("card 4111 1111 1111 1112 is not valid")]
    [InlineData("Order 12345 shipped")]
    [InlineData("0x000000F247FFE1C8 = 0x0000000000000190")]
    [InlineData("dd 0000000000000190 L2")]
    [InlineData("Token:       0000000002000003")]
    [InlineData("mdToken:         0000000002000003")]
    [InlineData("Token: 0x0000000002000004 (a metadata token)")]
    [InlineData("User left-clicked “Save” in Example Editor")]
    public void Ordinary_text_is_not_reported(string text) => Assert.Empty(SensitiveText.Find(text));

    [Fact]
    public void Custom_words_and_patterns_are_found_and_bad_patterns_ignored()
    {
        var terms = new[] { "Project Falcon", "/CUST-\\d{5}/", "/[unclosed/" };
        var f = SensitiveText.Find("Ticket CUST-48213 for project falcon", terms);
        Assert.Equal(2, f.Count(x => x.Kind == SensitiveKind.CustomTerm));
        Assert.NotEmpty(new PrivacyOptions { CustomTerms = new[] { "/[unclosed/" } }.Validate());
        Assert.Empty(new PrivacyOptions { CustomTerms = terms.Take(2).ToList() }.Validate());
    }

    [Fact]
    public void Overlapping_findings_are_reported_once_and_previews_hide_the_value()
    {
        var f = SensitiveText.Find("Password=someone@example.com;");
        Assert.Single(f);
        Assert.Equal("so•••om", SensitiveText.Preview("someone@example.com"));
        Assert.Equal("••••", SensitiveText.Preview("1234"));
    }

    [Fact]
    public void Recognised_words_map_to_the_area_of_the_match()
    {
        var lines = new[]
        {
            new OcrLine(new[]
            {
                new OcrWord("Mail:", new PixelRect(10, 10, 40, 12)),
                new OcrWord("someone@example.com", new PixelRect(55, 10, 150, 12)),
            }),
            new OcrLine(new[] { new OcrWord("+44", new PixelRect(10, 40, 30, 12)), new OcrWord("20", new PixelRect(45, 40, 20, 12)),
                new OcrWord("7946", new PixelRect(70, 40, 40, 12)), new OcrWord("0958", new PixelRect(115, 40, 40, 12)) }),
        };
        var found = PrivacyScanner.FindInLines(lines).ToList();
        var mail = Assert.Single(found, f => f.Kind == SensitiveKind.Email);
        Assert.True(mail.Area.X <= 55 && mail.Area.Right >= 205 && mail.Area.X > 40, mail.Area.ToString());
        var phone = Assert.Single(found, f => f.Kind == SensitiveKind.Phone);
        Assert.True(phone.Area.X <= 10 && phone.Area.Right >= 155);
    }

    [Fact]
    public void Identity_is_replaced_by_placeholders_only_as_whole_words()
    {
        var t = PrivacyScanner.StripIdentity(@"Opened C:\Users\JDoe\Documents\a.txt on DESKTOP-7Q as jdoe (jdoes is another)", "jdoe", "DESKTOP-7Q", @"C:\Users\JDoe");
        Assert.Equal(@"Opened %USERPROFILE%\Documents\a.txt on [computer] as [user] (jdoes is another)", t);
        const string same = "nothing here";
        Assert.Same(same, PrivacyScanner.StripIdentity(same, "jdoe", "PC1", @"C:\Users\jdoe"));
    }
}

/// <summary>The scan over a recording, hiding what was found, and the check before saving.</summary>
public sealed class PrivacyFlowTests : IDisposable
{
    private sealed class FakeOcr : ITextRecognizer
    {
        public bool IsAvailable { get; set; } = true;
        public bool Fails;
        public int Calls;
        public Task<IReadOnlyList<OcrLine>> RecognizeAsync(string imagePath, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Fails) throw new System.Runtime.InteropServices.COMException("The picture cannot be read.");
            IReadOnlyList<OcrLine> lines = new[] { new OcrLine(new[] { new OcrWord("someone@example.com", new PixelRect(20, 20, 120, 14)) }) };
            return Task.FromResult(lines);
        }
    }

    private sealed class FakePrivacyUi : IPrivacyUi
    {
        public PrivacyAction Action = PrivacyAction.HideSelected;
        public List<IReadOnlyList<PrivacyFinding>> Shown { get; } = new();
        public bool? LastBeforeSave;
        public string? LastUnseen;
        public PrivacyDecision Review(IReadOnlyList<PrivacyFinding> findings, bool beforeSave, string? unseen)
        {
            Shown.Add(findings);
            LastBeforeSave = beforeSave;
            LastUnseen = unseen;
            return new PrivacyDecision(Action, Action == PrivacyAction.HideSelected ? findings : Array.Empty<PrivacyFinding>());
        }
    }

    private readonly TempDir _dir = new();
    private readonly FileRecordingStore _store;
    private readonly RecordingSession _session;
    private readonly FakeOcr _ocr = new();

    public PrivacyFlowTests()
    {
        _store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        _session = SampleSessions.ThreeSteps();
        _session.Id = Guid.NewGuid();
        _session.Steps[0].Comment = "Send it to someone@example.com";
        _session.Steps[2].WindowTitle = "Server=db;Password=Hunter2x; - Example Editor";
        _store.Create(_session);
        using (var frame = CapturedFrame.Allocate(new PixelRect(0, 0, 200, 100)))
        {
            Array.Fill(frame.Pixels, (byte)255);
            using var s = _store.CreateScreenshot(_session.Id, 1, out var rel);
            new WicPngEncoder().EncodePng(frame, s);
            _session.Steps[0].ScreenshotFile = rel;
        }
        _session.Steps[1].ScreenshotStatus = ScreenshotStatus.Disabled;
        _session.Steps[1].ScreenshotFile = null;
        _store.Save(_session);
    }

    public void Dispose() => _dir.Dispose();

    [Fact]
    public async Task Scan_finds_texts_and_screenshot_words_with_areas()
    {
        var findings = await PrivacyScanner.ScanAsync(_session, _store, _ocr, PrivacyOptions.Defaults);
        Assert.Contains(findings, f => f.StepNumber == 1 && f.Place == FindingPlace.Note && f.Kind == SensitiveKind.Email);
        Assert.Contains(findings, f => f.StepNumber == 3 && f.Place == FindingPlace.WindowTitle && f.Kind == SensitiveKind.ConnectionSecret);
        var shot = Assert.Single(findings, f => f.Place == FindingPlace.Screenshot);
        Assert.Equal(1, shot.StepNumber);
        Assert.NotNull(shot.Area);
        Assert.Equal(1, _ocr.Calls); // only the step with a screenshot is read

        _ocr.IsAvailable = false;
        Assert.DoesNotContain(await PrivacyScanner.ScanAsync(_session, _store, _ocr, PrivacyOptions.Defaults), f => f.Place == FindingPlace.Screenshot);
    }

    private (RecorderViewModel Vm, FakeRecordingService Rec, FakePrivacyUi Ui, FakeExporter Exporter) ViewModel(InMemorySettingsService? settings = null, FakeMessages? messages = null)
    {
        var rec = new FakeRecordingService();
        var ui = new FakePrivacyUi();
        var exporter = new FakeExporter();
        var png = new WicPngEncoder();
        var vm = new RecorderViewModel(rec, settings ?? new InMemorySettingsService(), exporter, _store, new FakeCapture(), new FakeCommentUi(), messages ?? new FakeMessages(),
            new FakeFiles(), new FakeDialogs(), new NullShell(), new FakeClock(), new FakeOverlay(), new SessionEditor(_store, png, png, null),
            textRecognizer: _ocr, privacyUi: ui);
        return (vm, rec, ui, exporter);
    }

    private static async Task ToReview(RecorderViewModel vm, FakeRecordingService rec, RecordingSession session)
    {
        await vm.StartAsync();
        await vm.StopAsync();
        rec.OpenForReview(session);
        // Rebuild the review on the real session.
        vm.GetType().GetMethod("BuildReview", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(vm, new object[] { session });
    }

    [Fact]
    public async Task Hiding_blacks_out_screenshot_words_and_replaces_texts_and_notes_what_was_hidden()
    {
        var (vm, rec, ui, _) = ViewModel();
        await ToReview(vm, rec, _session);
        Assert.True(await vm.CheckPrivacyAsync(beforeSave: false));
        Assert.Single(ui.Shown);

        var step1 = _session.Steps[0];
        Assert.Equal("Send it to [hidden]", step1.Comment);
        Assert.Equal(1, step1.RedactedAreas);
        Assert.Contains("e-mail address", step1.HiddenWhat);
        Assert.Contains("[hidden]", _session.Steps[2].WindowTitle);
        using var fs = File.OpenRead(_store.ResolveScreenshot(_session.Id, step1.ScreenshotFile)!);
        using var frame = new WicPngEncoder().DecodePng(fs);
        Assert.Equal(0, frame.Pixels[27 * frame.Stride + 60 * 4]); // inside the recognised word: black now
        Assert.Contains("e-mail address", string.Join(" ", ClickTrail.Core.Text.StepDetails.For(step1, _session.StartedAt).Select(d => d.Value)));
    }

    [Fact]
    public async Task Save_checks_first_can_be_cancelled_and_does_not_ask_twice()
    {
        var (vm, rec, ui, exporter) = ViewModel();
        await ToReview(vm, rec, _session);

        ui.Action = PrivacyAction.Cancel;
        Assert.False(await vm.SaveAsync());
        Assert.Empty(exporter.Requests);
        Assert.True(ui.LastBeforeSave);

        ui.Action = PrivacyAction.Continue;
        Assert.True(await vm.SaveAsync());
        Assert.Single(exporter.Requests);
        Assert.Equal("Send it to someone@example.com", _session.Steps[0].Comment); // saved without hiding, as chosen

        Assert.True(await vm.SaveAsync());
        Assert.Equal(2, ui.Shown.Count); // unchanged since the last check: not asked again
    }

    [Fact]
    public async Task With_that_setting_what_is_found_is_hidden_without_a_question_and_told_after_the_save()
    {
        var settings = new InMemorySettingsService();
        Assert.Empty(settings.TryUpdate(new RecorderSettings { Privacy = new PrivacyOptions { HideWithoutAsking = true } }));
        var messages = new FakeMessages();
        var (vm, rec, ui, exporter) = ViewModel(settings, messages);
        await ToReview(vm, rec, _session);
        Assert.True(await vm.SaveAsync());
        Assert.Empty(ui.Shown);
        Assert.Single(exporter.Requests);
        Assert.Equal("Send it to [hidden]", _session.Steps[0].Comment);
        Assert.Equal(1, _session.Steps[0].RedactedAreas);
        Assert.StartsWith("Hidden before saving: ", vm.Tip!.Text);
        Assert.Contains("e-mail address (step 1)", vm.Tip.Text);
        Assert.DoesNotContain("someone", vm.Tip.Text);
        vm.DismissTipCommand.Execute();
        Assert.NotEqual(ReviewTips.Hidden, vm.Tip?.Id);

        // The black box stays, the texts can be brought back; the next save hides them again.
        Assert.True(vm.Undo());
        Assert.Equal("Send it to someone@example.com", rec.Session!.Steps[0].Comment);
        Assert.Equal(1, rec.Session.Steps[0].RedactedAreas);
        Assert.True(await vm.SaveAsync());
        Assert.Equal("Send it to [hidden]", rec.Session.Steps[0].Comment);
        Assert.Equal(2, exporter.Requests.Count);
        exporter.Requests.RemoveAt(1);

        // Asked for by hand, the window comes as always.
        _session.Steps[1].Comment = "Or to someone.else@example.com";
        Assert.True(await vm.CheckPrivacyAsync(beforeSave: false));
        Assert.Single(ui.Shown);

        // A picture that cannot be changed stops the save.
        _session.Steps[0].Comment = "Write to me@example.com";
        File.WriteAllText(_store.ResolveScreenshot(_session.Id, _session.Steps[0].ScreenshotFile)!, "no picture");
        vm.GetType().GetMethod("AfterEdit", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(vm, new object?[] { _session, null });
        Assert.False(await vm.SaveAsync());
        Assert.Single(exporter.Requests);
        Assert.Contains(messages.Errors, e => e.Contains("could not be changed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_screenshot_that_could_not_be_looked_at_is_told_and_never_called_clean()
    {
        const string unseen = "These screenshots could not be looked at: step 1. Look through them yourself before sharing.";
        _ocr.Fails = true;
        var settings = new InMemorySettingsService();
        var messages = new FakeMessages();
        var (vm, rec, ui, exporter) = ViewModel(settings, messages);
        await ToReview(vm, rec, _session);
        // Beside what was found.
        ui.Action = PrivacyAction.Cancel;
        await vm.CheckPrivacyAsync(beforeSave: false);
        Assert.Equal(unseen, ui.LastUnseen);
        Assert.DoesNotContain(ui.Shown[0], f => f.Place == FindingPlace.Screenshot);

        // With nothing found in the texts.
        _session.Steps[0].Comment = "Save it";
        _session.Steps[2].WindowTitle = "Example Editor";
        Assert.True(await vm.CheckPrivacyAsync(beforeSave: false));
        Assert.Equal("No private information was found in what could be looked at.\n\n" + unseen, messages.Told[^1]);

        // Before saving, the person decides.
        Edited();
        messages.YesNoAnswer = false;
        Assert.False(await vm.SaveAsync());
        Assert.Empty(exporter.Requests);
        Assert.StartsWith(unseen, messages.Questions[^1]);
        messages.YesNoAnswer = true;
        Assert.True(await vm.SaveAsync());
        Assert.Single(exporter.Requests);
        int asked = messages.Questions.Count;
        Assert.True(await vm.SaveAsync());   // nothing changed since: not asked again
        Assert.Equal(asked, messages.Questions.Count);

        // Who wants no questions is told after the save.
        Assert.Empty(settings.TryUpdate(new RecorderSettings { Privacy = new PrivacyOptions { HideWithoutAsking = true } }));
        Edited();
        Assert.True(await vm.SaveAsync());
        Assert.Equal(unseen, vm.Tip!.Text);
        _session.Steps[0].Comment = "Send it to someone@example.com";
        Edited();
        Assert.True(await vm.SaveAsync());
        Assert.Equal("Hidden before saving: e-mail address (step 1). " + unseen, vm.Tip!.Text);
        Assert.Equal(asked, messages.Questions.Count);

        // On a computer that cannot read text in pictures at all, that is what is told.
        (_ocr.Fails, _ocr.IsAvailable) = (false, false);
        await vm.CheckPrivacyAsync(beforeSave: false);
        Assert.Contains("could not be read on this computer", messages.Told[^1]);
        // Nothing is to be told of a guide without screenshots.
        var none = new List<int>();
        _session.Steps[0].ScreenshotFile = null;
        await PrivacyScanner.ScanAsync(_session, _store, null, PrivacyOptions.Defaults, unseen: none);
        Assert.Null(PrivacyHiding.Unseen(none, false));

        void Edited() => vm.GetType().GetMethod("AfterEdit", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(vm, new object?[] { _session, null });
    }

    [Fact]
    public async Task Names_of_accounts_can_be_left_out_and_code_keeps_its_words()
    {
        _session.Steps[1].Description = "Click “Subscription: Contoso Production” in “Portal”";
        _session.Steps[2].Kept = KeptText.Of(KeptTextKind.Code, "string account: owner\nvar name = Find(\"Subscription: None\");\n// Account: Contoso", "csharp");
        _store.Save(_session);
        var found = (await PrivacyScanner.ScanAsync(_session, _store, null, PrivacyOptions.Defaults)).Where(f => f.Kind == SensitiveKind.AccountName).ToList();
        Assert.Equal((2, FindingPlace.Description, "Contoso Production"), (Assert.Single(found).StepNumber, found[0].Place, found[0].Match));
        Assert.DoesNotContain(await PrivacyScanner.ScanAsync(_session, _store, null, new PrivacyOptions { FindAccountNames = false }), f => f.Kind == SensitiveKind.AccountName);
        // A name is taken away where it stands alone.
        _session.Steps[1].Comment = "Contoso Productions and Contoso Production";
        PrivacyHiding.Hide(_session, found, new SessionEditor(_store, new WicPngEncoder(), new WicPngEncoder()), new ReviewEditor(_store).ReplaceText);
        Assert.Equal("Contoso Productions and [hidden]", _session.Steps[1].Comment);
        Assert.Equal("Click “Subscription: [hidden]” in “Portal”", _session.Steps[1].Description);
    }

    [Fact]
    public async Task Removing_identity_is_one_undoable_edit()
    {
        _session.Steps[0].WindowTitle = Environment.UserName + " - files on " + Environment.MachineName;
        _store.Save(_session);
        var (vm, rec, _, _) = ViewModel();
        await ToReview(vm, rec, _session);
        Assert.True(vm.RemoveIdentity() >= 1);
        Assert.Equal("[user] - files on [computer]", _session.Steps[0].WindowTitle);
        Assert.True(vm.Undo());
        Assert.StartsWith(Environment.UserName, rec.Session!.Steps[0].WindowTitle);
    }
}

/// <summary>Password fields are blacked out while recording.</summary>
public sealed class PasswordFieldTests : IDisposable
{
    private readonly FakeInputService _input = new();
    private readonly FakeInspector _inspector = new();
    private readonly TempDir _dir = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly RecordingService _service;
    private readonly SemaphoreSlim _steps = new(0);

    public PasswordFieldTests()
    {
        _service = new RecordingService(_input, new FakeWindows(), _inspector, new FakeCapture(), new FakeEncoder(), new FileRecordingStore(_dir.Path), _settings, new FakeClock());
        _service.StepRecorded += (_, _) => _steps.Release();
    }

    public void Dispose()
    {
        _service.ShutdownAsync().Wait(5000);
        _dir.Dispose();
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task A_clicked_password_field_is_blacked_out_when_the_option_is_on(bool option, int hidden)
    {
        Assert.Empty(_settings.TryUpdate(new RecorderSettings { Privacy = new PrivacyOptions { HidePasswordFields = option } }));
        _inspector.Handler = p => Task.FromResult(new UiElementInfo(null, "edit", new PixelRect(5, 5, 30, 10), null, IsPassword: true));
        await _service.StartAsync();
        _input.Current.RightClick(x: 10, y: 10);
        Assert.True(await _steps.WaitAsync(TimeSpan.FromSeconds(10)));
        var step = Assert.Single((await _service.StopAsync()).Steps);
        Assert.Equal(hidden, step.RedactedAreas);
        Assert.Equal(option ? "password field" : null, step.HiddenWhat);
    }
}

/// <summary>The text recognition built into the system, on a rendered picture (skipped where it is not installed).</summary>
public sealed class SystemTextRecognizerTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    [Fact]
    public async Task Reads_an_email_address_from_a_screenshot_and_finds_it()
    {
        var path = Path.Combine(_dir.Path, "text.png");
        StaTest.Run(() =>
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 900, 160));
                var ft = new FormattedText("Account owner: someone@example.com", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 34, Brushes.Black, 1.0);
                dc.DrawText(ft, new Point(30, 50));
            }
            var rtb = new RenderTargetBitmap(900, 160, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(path);
            enc.Save(fs);
        });
        var ocr = new SystemTextRecognizer();
        if (!ocr.IsAvailable)
        {
            Assert.True(Environment.GetEnvironmentVariable("CT_REQUIRE_OCR") != "1", "text recognition is not available");
            return; // no recognition language installed on this machine
        }
        var lines = await ocr.RecognizeAsync(path);
        Assert.NotEmpty(lines);
        var found = PrivacyScanner.FindInLines(lines).ToList();
        var mail = Assert.Single(found, f => f.Kind == SensitiveKind.Email);
        Assert.InRange(mail.Area.Y, 30, 110);
        Assert.True(mail.Area.X > 200, $"the address starts after the label, not at {mail.Area.X}");
    }
}
