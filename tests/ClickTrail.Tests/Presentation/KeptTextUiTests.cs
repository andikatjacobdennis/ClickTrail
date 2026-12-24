using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Presentation.Views;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>Keeping typed text and the text of programs: how it is turned on, how it is said, and how it is shown, changed, found and copied.</summary>
public sealed class KeptTextUiTests : IDisposable
{
    private static readonly RecordingOptions Keeping = RecordingOptions.Defaults with { KeepTypedText = true, KeepShownText = true, ShownTextApps = new[] { "orders" } };
    private const string Screen = "PS C:\\guide> git status\nOn branch main\nnothing to commit, working tree clean";

    private readonly TempDir _dir = new();
    private readonly FakeMessages _said = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly FakeRecordingService _rec = new();
    private readonly FakeEditUi _forms = new();
    private readonly Copied _clipboard = new();

    public void Dispose() => _dir.Dispose();

    private sealed class Copied : IClipboardService
    {
        public string Html = "", Text = "";
        public bool SetGuide(string html, string text) { (Html, Text) = (html, text); return true; }
        public bool SetStep(BitmapSource? image, string html, string text) { (Html, Text) = (html, text); return true; }
        public bool SetText(string text) { Text = text; return true; }
    }

    private RecorderViewModel Recorder() => new(_rec, _settings, new FakeExporter(), new FileRecordingStore(_dir.Path), new FakeCapture(), new FakeCommentUi(), _said,
        new FakeFiles(), new FakeDialogs(), new NullShell(), new FakeClock(), new FakeOverlay(), new FakeEditor(), _forms, new ClickTrail.Core.Editing.ReviewEditor(), clipboard: _clipboard);

    private async Task<RecorderViewModel> Review()
    {
        var vm = Recorder();
        await vm.StartAsync();
        await vm.StopAsync();
        var steps = _rec.Session!.Steps;
        steps[0].Description = "Type “Contoso” in “Name”";
        (steps[0].Action, steps[0].Kept) = (ActionKind.TypeText, KeptText.Of(KeptTextKind.Typed, "Contoso"));
        steps.Add(new RecordedStep
        {
            Number = 2, Description = "User pressed Enter in Terminal", Action = ActionKind.KeyPress, KeyChord = "Enter", ScreenshotStatus = ScreenshotStatus.Disabled,
            Comment = "Shows what has changed", Kept = KeptText.Of(KeptTextKind.Terminal, Screen),
        });
        vm.SearchText = " ";
        vm.SearchText = "";
        return vm;
    }

    // ------------------------------------------------------------------ settings

    private SettingsViewModel Page(ISettingsService? settings = null) => new(settings ?? _settings, new FakeFiles(), _said, presets: new PresetStore(Path.Combine(_dir.Path, "presets")));

    [Fact]
    public void The_page_keeps_what_is_chosen_and_nothing_is_kept_before_that()
    {
        var page = Page();
        Assert.False(page.KeepTypedText || page.KeepShownText);
        Assert.True(page.TextsAllowed);
        (page.KeepTypedText, page.KeepShownText, page.ShownTextApps) = (true, true, "Orders.exe, host");
        Assert.Empty(page.Apply());
        var kept = _settings.Current.Recording;
        Assert.True(kept.KeepTypedText && kept.KeepShownText);
        Assert.Equal(new[] { "orders", "host" }, kept.ShownTextApps);
        Assert.Equal((true, true, "orders, host"), (Page().KeepTypedText, Page().KeepShownText, Page().ShownTextApps));

        foreach (var (words, page_) in new[] { ("typed", 2), ("type", 2), ("terminal", 2), ("code editor", 2), ("password", 3), ("card number", 3), ("fields black out", 3), ("permission", 2), ("countdown", 2), ("remote", 2) })
        {
            page.FindText = words;
            Assert.Equal(page_, page.SelectedPage);
            Assert.DoesNotContain("No setting", page.FindResult);
        }
    }

    [Fact]
    public void The_global_keys_stay_as_the_page_for_them_left_them()
    {
        var page = Page();
        var keys = GlobalShortcuts.Defaults with { Pause = "Ctrl+Shift+P" };
        _settings.TryUpdate(_settings.Current with { Recording = _settings.Current.Recording with { Shortcuts = keys } });
        Assert.Empty(Page().Apply());
        Assert.Equal(keys, _settings.Current.Recording.Shortcuts);
        // Settings was open while they were changed on their own page.
        var dialogs = new FakeDialogs();
        page = new SettingsViewModel(_settings, new FakeFiles(), _said, dialogs, presets: new PresetStore(Path.Combine(_dir.Path, "presets")));
        dialogs.WhileShown = () => _settings.TryUpdate(_settings.Current with { Recording = _settings.Current.Recording with { Shortcuts = keys with { Stop = "Ctrl+Shift+S" } } });
        page.ShortcutsCommand.Execute();
        Assert.Empty(page.Apply());
        Assert.Equal("Ctrl+Shift+S", _settings.Current.Recording.Shortcuts.Stop);
    }

    [Fact]
    public void No_preset_turns_it_on_and_only_the_private_one_turns_it_off()
    {
        var store = new PresetStore(Path.Combine(_dir.Path, "presets"));
        var path = store.Save("Theirs", "", new RecorderSettings { Recording = Keeping });
        Assert.DoesNotContain("orders", File.ReadAllText(path));
        // Also not one that somebody wrote by hand.
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"keepTypedText\": false", "\"keepTypedText\": true").Replace("\"keepShownText\": false", "\"keepShownText\": true"));
        Assert.Contains("\"keepTypedText\": true", File.ReadAllText(path));
        var theirs = PresetStore.TryRead(path)!;
        Assert.False(PresetStore.Apply(new RecorderSettings(), theirs).Recording is { KeepTypedText: true } or { KeepShownText: true });

        var mine = new RecorderSettings { Recording = Keeping };
        foreach (var preset in PresetStore.BuiltIn.Append(theirs))
        {
            var after = PresetStore.Apply(mine, preset).Recording;
            bool off = preset.Name == "Privacy first";
            Assert.Equal((!off, !off), (after.KeepTypedText, after.KeepShownText));
            Assert.Equal(new[] { "orders" }, after.ShownTextApps);
        }

        // On the page: what was just ticked is not lost with a preset.
        var page = Page();
        (page.KeepTypedText, page.ShownTextApps) = (true, "host");
        page.SelectedPreset = page.Presets.Single(p => p.Name == "Coding tutorial");
        page.ApplyPresetCommand.Execute();
        Assert.Equal((true, false, "host", 3), (page.KeepTypedText, page.KeepShownText, page.ShownTextApps, page.CountdownSeconds));
        page.SelectedPreset = page.Presets.Single(p => p.Name == "Privacy first");
        page.ApplyPresetCommand.Execute();
        Assert.False(page.KeepTypedText);
    }

    [Fact]
    public void An_organisation_can_turn_it_off_and_the_own_choice_comes_back_when_the_rule_goes()
    {
        var rules = new OrganizationPolicy { DisableTextRecording = true };
        Assert.True(rules.IsManaged);
        Assert.Equal("typed text and the text of programs cannot be kept", Assert.Single(rules.Describe()));
        var saved = new RecorderSettings { Recording = Keeping };
        var now = rules.Enforce(saved);
        Assert.False(now.Recording.KeepTypedText || now.Recording.KeepShownText || now.Recording.ShownTextApps.Count > 0);
        Assert.Equal(Keeping with { CountdownSeconds = 5 }, rules.UserPart(now with { Recording = now.Recording with { CountdownSeconds = 5 } }, saved).Recording);
        Assert.Equal(saved, OrganizationPolicy.None.Enforce(saved));

        var own = new InMemorySettingsService();
        own.TryUpdate(saved);
        var page = Page(new PolicySettingsService(own, rules));
        Assert.False(page.TextsAllowed || page.KeepTypedText);
        Assert.Contains("the text of programs cannot be kept", page.ManagedText);
        Assert.Empty(page.Apply());
        Assert.True(own.Current.Recording.KeepTypedText);

        var root = @"Software\ClickTrailTests\" + Guid.NewGuid().ToString("N");
        try
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(root)) key.SetValue("DisableTextRecording", 1, Microsoft.Win32.RegistryValueKind.DWord);
            Assert.True(ClickTrail.Windows.PolicyReader.Read(Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.CurrentUser, root).DisableTextRecording);
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false); }
    }

    [Fact]
    public void Diagnostics_say_that_it_is_on_and_not_for_which_programs()
    {
        var text = JsonSerializer.Serialize(Diagnostics.Anonymize(new RecorderSettings { Recording = Keeping }));
        Assert.Contains("\"KeepTypedText\":true", text);
        Assert.Contains("\"shownTextApps\":1", text);
        Assert.DoesNotContain("orders", text);
    }

    // ------------------------------------------------------------------ while recording

    [Fact]
    public async Task The_recorder_says_that_texts_are_kept_and_a_recording_that_nobody_sees_keeps_none()
    {
        var vm = Recorder();
        await vm.StartAsync();
        Assert.True(_rec.MayKeepTexts);
        Assert.Null(vm.TextsNote);
        Assert.DoesNotContain("text", vm.StatusLine);
        await vm.StopAsync();

        _settings.TryUpdate(_settings.Current with { Recording = Keeping });
        vm = Recorder();
        Assert.Null(vm.TextsNote);          // nothing is recorded yet
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        await vm.StartAsync();
        Assert.Equal("Text is kept", vm.TextsNote);
        Assert.EndsWith(" · text is kept", vm.StatusLine);
        Assert.StartsWith("What you type into fields and what terminals and code editors show is kept", vm.TextsTip);
        Assert.Contains(nameof(vm.TextsNote), raised);
        _settings.TryUpdate(_settings.Current with { Recording = Keeping with { KeepTypedText = false } });
        Assert.StartsWith("What terminals and code editors show is kept", vm.TextsTip);
        await vm.PauseAsync();
        Assert.Null(vm.TextsNote);
        await vm.StopAsync();

        vm = Recorder();
        await vm.HandleArgumentsAsync(new InstanceArguments { ShowWindow = false, Start = true });
        Assert.False(_rec.MayKeepTexts);
        Assert.Null(vm.TextsNote);
        await vm.StopAsync();
        // The next one, started in the window, does again.
        vm.WindowIsShown();
        vm = Recorder();
        await vm.StartAsync();
        Assert.True(_rec.MayKeepTexts);
    }

    [Fact]
    public void The_program_gives_the_recording_something_to_read_texts_with()
    {
        var container = new Prism.DryIoc.DryIocContainerExtension();
        ClickTrail.Presentation.PresentationRegistrations.Register(container, Path.Combine(_dir.Path, "sessions"), Path.Combine(_dir.Path, "settings.json"));
        var service = Assert.IsType<RecordingService>(container.Resolve(typeof(IRecordingService)));
        var reader = typeof(RecordingService).GetField("_texts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(service);
        Assert.Same(container.Resolve(typeof(IShownTextReader)), Assert.IsType<ClickTrail.Windows.ShownTextReader>(reader));
        ((IDisposable)reader).Dispose();
    }

    /// <summary>The window in which a step is edited, with the text under it. Set CT_SNAPSHOT_DIR to look at it.</summary>
    [Theory]
    [InlineData(ThemeVariant.ModernLight)]
    [InlineData(ThemeVariant.ModernDark)]
    [InlineData(ThemeVariant.Contrast)]
    [InlineData(ThemeVariant.Classic)]
    public void The_form_of_a_step_has_a_box_for_its_text(ThemeVariant variant) => StaTest.Run(() =>
    {
        var window = StepEditUi.WindowOfStep(2, "User pressed Enter in Terminal", "Shows what has changed", KeptText.Of(KeptTextKind.Terminal, Screen + "\n" + new string('─', 132)));
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        content.SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "UiFontFamily");
        content.VerticalAlignment = VerticalAlignment.Top;
        ReviewRenderingTests.Snapshot(variant, "edit-text", 504, 520, content);
        var boxes = Inside<TextBox>(content).ToList();
        Assert.Equal(new[] { "Description", "Text in the terminal (empty to leave it out)", "Note shown under the step (optional)" }, boxes.Select(System.Windows.Automation.AutomationProperties.GetName));
        Assert.Equal((TextWrapping.NoWrap, ScrollBarVisibility.Auto), (boxes[1].TextWrapping, boxes[1].HorizontalScrollBarVisibility));
        Assert.StartsWith(Screen, boxes[1].Text);
    });

    private static IEnumerable<T> Inside<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var more in Inside<T>(child)) yield return more;
        }
    }

    // ------------------------------------------------------------------ in the review

    [Fact]
    public async Task A_text_under_a_step_is_shown_found_changed_and_taken_out()
    {
        var vm = await Review();
        // A short text stands in the sentence, a screen under it.
        Assert.Equal((false, true), (vm.ReviewSteps[0].HasKept, vm.ReviewSteps[1].HasKept));
        Assert.Equal(("Text in the terminal", Screen), (vm.ReviewSteps[1].KeptTitle, vm.ReviewSteps[1].KeptWords));
        vm.SearchText = "working tree";
        Assert.Equal(2, Assert.Single(vm.ReviewSteps).Number);
        vm.SearchText = "";

        _forms.NextStepEdit = new StepEdit("Type “Contoso” in “Name”", "Press Tab next");
        Assert.True(vm.EditStep(vm.ReviewSteps[0]));
        Assert.Null(_forms.ShownKept);
        Assert.Equal("Contoso", vm.ReviewSteps[0].Step.Kept!.Text);

        _forms.NextStepEdit = new StepEdit("See what has changed", "Shows what has changed", "git status\nOn branch main");
        Assert.True(vm.EditStep(vm.ReviewSteps[1]));
        Assert.Equal(Screen, _forms.ShownKept!.Text);
        Assert.Equal("git status\nOn branch main", vm.ReviewSteps[1].KeptWords);
        Assert.Equal(KeptTextKind.Terminal, vm.ReviewSteps[1].Step.Kept!.Kind);
        // A form that did not show the text leaves it, and one that comes back empty takes it out.
        _forms.NextStepEdit = new StepEdit("See the changes", null);
        Assert.True(vm.EditStep(vm.ReviewSteps[1]));
        Assert.True(vm.ReviewSteps[1].HasKept);
        _forms.NextStepEdit = new StepEdit("See the changes", null, " \r\n");
        Assert.True(vm.EditStep(vm.ReviewSteps[1]));
        Assert.Null(vm.ReviewSteps[1].Step.Kept);
        Assert.True(vm.Undo());
        Assert.Equal("git status\nOn branch main", vm.ReviewSteps[1].KeptWords);
    }

    [Fact]
    public async Task A_copied_step_has_its_text_line_by_line()
    {
        var vm = await Review();
        vm.ReviewSteps[1].Step.Kept = KeptText.Of(KeptTextKind.Code, "if (a < b)\n    Swap(a, b);", "csharp");
        Assert.True(vm.CopyStep(vm.ReviewSteps[1]));
        Assert.Contains("\r\nCode on the screen:\r\nif (a < b)\r\n    Swap(a, b);\r\nNote: Shows what has changed", _clipboard.Text);
        Assert.Contains("<p>Code on the screen:</p><pre>if (a &lt; b)\n    Swap(a, b);</pre>", _clipboard.Html);
        Assert.True(vm.CopyStep(vm.ReviewSteps[0]));
        Assert.DoesNotContain("Typed text", _clipboard.Text);
        Assert.True(vm.CopyGuide());
        Assert.Contains("Swap(a, b);", _clipboard.Text);
        Assert.Contains("Swap(a, b);", _clipboard.Html);
    }

    [Theory]
    [InlineData(ThemeVariant.Classic)]
    [InlineData(ThemeVariant.ModernLight)]
    [InlineData(ThemeVariant.ModernDark)]
    [InlineData(ThemeVariant.Contrast)]
    public async Task The_text_is_drawn_under_its_step(ThemeVariant variant)
    {
        var vm = await Review();
        vm.ReviewSteps[1].Step.Kept = KeptText.Of(KeptTextKind.Terminal, Screen + "\n\n" + string.Join('\n', Enumerable.Range(1, 30).Select(i => $"{i,3}  modified:   src/Orders/Order{i}.cs" + (i == 4 ? new string('.', 150) : ""))));
        StaTest.Run(() =>
        {
            Styles();
            ReviewRenderingTests.Snapshot(variant, "review-text", 980, 900, new ReviewView { DataContext = vm });
        });
    }

    [Theory]
    [InlineData(ThemeVariant.Classic, false)]
    [InlineData(ThemeVariant.ModernLight, false)]
    [InlineData(ThemeVariant.ModernDark, false)]
    [InlineData(ThemeVariant.ModernLight, true)]
    public void The_page_with_the_choices_is_drawn(ThemeVariant variant, bool forbidden) => StaTest.Run(() =>
    {
        Styles();
        _settings.TryUpdate(_settings.Current with { Recording = Keeping });
        var page = Page(forbidden ? new PolicySettingsService(_settings, new OrganizationPolicy { DisableTextRecording = true }) : _settings);
        page.SelectedPage = 2;
        ReviewRenderingTests.Snapshot(variant, "settings-texts" + (forbidden ? "-forbidden" : ""), 660, 640, new SettingsView { DataContext = page });
    });

    private static void Styles()
    {
        if (Application.Current!.Resources.MergedDictionaries.Count == 0)
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(ThemeService.ControlsUri) });
    }
}
