using System.Windows;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.State;
using ClickTrail.Core.Storage;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Presentation.Views;
using ClickTrail.Tests.Export;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>Shortcuts, presets, finding settings, the command palette, tips and the tour.</summary>
public sealed class UsabilityTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    [Theory]
    [InlineData("ctrl+alt+f9", "Ctrl+Alt+F9")]
    [InlineData(" Ctrl + Shift + k ", "Ctrl+Shift+K")]
    [InlineData("win+alt+PageUp", "Alt+Win+PageUp")]
    [InlineData("F8", "F8")]
    [InlineData("Ctrl+Alt+7", "Ctrl+Alt+7")]
    public void Shortcuts_parse_and_print_the_same_way(string typed, string expected) =>
        Assert.Equal(expected, KeyCombo.Parse(typed)?.ToString());

    [Theory]
    [InlineData("")]
    [InlineData("k")]          // no modifier: would steal typing
    [InlineData("Shift+K")]
    [InlineData("Ctrl+Alt")]   // no key
    [InlineData("Ctrl+K+L")]   // two keys
    [InlineData("Ctrl+F25")]
    [InlineData("Ctrl+é")]
    public void Unusable_shortcuts_are_refused(string typed) => Assert.Null(KeyCombo.Parse(typed));

    [Fact]
    public void Shortcut_sets_are_validated_and_map_to_virtual_keys()
    {
        Assert.Empty(GlobalShortcuts.Defaults.Validate());
        Assert.Contains("both use", string.Join(" ", (GlobalShortcuts.Defaults with { Pause = "Ctrl+Alt+F9" }).Validate()));
        Assert.NotEmpty((GlobalShortcuts.Defaults with { Stop = "nonsense" }).Validate());

        var keys = DesktopIntegration.FromSettings(GlobalShortcuts.Defaults with { Comment = "Ctrl+Shift+Win+K", CaptureNow = "Alt+5" });
        Assert.Equal(5, keys.Count);
        Assert.Equal(0x78u, keys.Single(k => k.Action == HotkeyAction.StartOrResume).Key); // F9
        var comment = keys.Single(k => k.Action == HotkeyAction.Comment);
        Assert.Equal((uint)'K', comment.Key);
        Assert.Equal(2u | 4u | 8u, comment.Modifiers);
        Assert.Equal((uint)'5', keys.Single(k => k.Action == HotkeyAction.CaptureNow).Key);
    }

    [Fact]
    public void Built_in_presets_are_valid_and_user_presets_round_trip_through_files()
    {
        foreach (var p in PresetStore.BuiltIn) Assert.Empty(SettingsValidator.Validate(p.Settings));
        var store = new PresetStore(Path.Combine(_dir.Path, "presets"));
        var mine = new RecorderSettings { OutputLocation = @"C:\secret\out.md", RecentScreenCaptureCount = 77, Recording = RecordingOptions.Defaults with { CountdownSeconds = 5 } };
        store.Save("Team: docs", "ours", mine);
        var all = store.All();
        var saved = all.Single(p => p.Name == "Team: docs");
        Assert.False(saved.BuiltIn);
        Assert.Equal(77, saved.Settings.RecentScreenCaptureCount);
        Assert.Null(saved.Settings.OutputLocation); // a folder is personal, never part of a preset

        var exported = store.Save(saved.Name, saved.Description, saved.Settings, Path.Combine(_dir.Path, "shared.ctpreset"));
        var other = new PresetStore(Path.Combine(_dir.Path, "other"));
        Assert.Equal(5, other.Import(exported).Settings.Recording.CountdownSeconds);
        File.WriteAllText(Path.Combine(_dir.Path, "bad.ctpreset"), "{\"format\":\"clicktrail.preset\",\"version\":1,\"name\":\"x\",\"settings\":{\"recentScreenCaptureCount\":0}}");
        Assert.Throws<InvalidDataException>(() => other.Import(Path.Combine(_dir.Path, "bad.ctpreset")));

        var applied = PresetStore.Apply(new RecorderSettings { OutputLocation = @"C:\mine\a.md", Theme = ThemePreference.Dark }, saved);
        Assert.Equal(@"C:\mine\a.md", applied.OutputLocation);
        Assert.Equal(ThemePreference.Dark, applied.Theme);
        Assert.Equal(77, applied.RecentScreenCaptureCount);

        Assert.True(store.Delete(saved));
        Assert.False(store.Delete(PresetStore.BuiltIn[0]));
        Assert.DoesNotContain(store.All(), p => p.Name == "Team: docs");
    }

    [Fact]
    public void Settings_page_applies_presets_finds_settings_and_edits_shortcuts()
    {
        var settings = new InMemorySettingsService();
        var page = new SettingsViewModel(settings, new FakeFiles(), new FakeMessages(), presets: new PresetStore(Path.Combine(_dir.Path, "p")))
        {
            OutputLocation = "",
        };
        Assert.Equal(PresetStore.BuiltIn.Count, page.Presets.Count);
        page.SelectedPreset = page.Presets.Single(p => p.Name == "Coding tutorial");
        Assert.Contains("halo", page.PresetDescription);
        page.ApplyPresetCommand.Execute();
        Assert.True(page.ShowCursorHalo);
        Assert.Equal(3, page.CountdownSeconds);
        Assert.Contains("Coding tutorial", page.PresetStatus);
        Assert.Equal(RecorderSettings.DefaultRecentScreenCaptureCount, settings.Current.RecentScreenCaptureCount); // not stored before OK

        page.NewPresetName = "Mine";
        page.SavePresetCommand.Execute();
        Assert.Contains(page.Presets, p => p.Name == "Mine");

        page.FindText = "countdown";
        Assert.Equal(2, page.SelectedPage);
        Assert.Contains("Recording", page.FindResult);
        page.FindText = "dark";
        Assert.Equal(0, page.SelectedPage);
        page.FindText = "zzz";
        Assert.Equal("No setting matches.", page.FindResult);

        page.KeyPause = "ctrl+shift+p";
        Assert.Empty(page.Apply());
        Assert.Equal("Ctrl+Shift+P", settings.Current.Recording.Shortcuts.Pause);
        page.KeyStop = "p";
        Assert.Contains("not a usable shortcut", Assert.Single(page.Apply()));
    }

    [Fact]
    public void Tips_follow_the_recording_and_dismissed_ones_stay_away()
    {
        var empty = new RecordingSession();
        Assert.Equal("empty", ReviewTips.Choose(empty, false, true, new HashSet<string>())!.Id);
        var s = SampleSessions.ThreeSteps();
        Assert.Equal("privacy", ReviewTips.Choose(s, privacyChecked: false, checkBeforeSaving: false, new HashSet<string>())!.Id);
        Assert.Equal("ai", ReviewTips.Choose(s, true, true, new HashSet<string> { "annotate" })!.Id);
        Assert.Null(ReviewTips.Choose(s, true, true, new HashSet<string> { "annotate", "ai", "palette" }));
    }

    [Fact]
    public async Task Palette_lists_runnable_commands_and_tips_can_be_dismissed_for_good()
    {
        var ui = new UiState(Path.Combine(_dir.Path, "ui.json"));
        var rec = new FakeRecordingService();
        var vm = new RecorderViewModel(rec, new InMemorySettingsService(), new FakeExporter(), new FileRecordingStore(_dir.Path), new FakeCapture(),
            new FakeCommentUi(), new FakeMessages(), new FakeFiles(), new FakeDialogs(), new NullShell(), new FakeClock(), new FakeOverlay(), new FakeEditor(),
            uiState: ui);
        var entries = vm.PaletteEntries();
        Assert.Contains(entries, e => e.Title == "Start Record" && e.CanRun);
        Assert.Contains(entries, e => e.Title == "Save as..." && !e.CanRun); // only in the review
        Assert.Contains(entries, e => e.Group == "Copy for AI" && e.Title == "Write test cases");
        Assert.True(entries.Single(e => e.Title == "Save as...").Matches("save"));
        Assert.True(entries.Single(e => e.Title == "Keyboard shortcuts").Matches("ctrl+/"));
        Assert.False(entries.Single(e => e.Title == "Keyboard shortcuts").Matches("save"));

        bool asked = false;
        vm.PaletteRequested += (_, _) => asked = true;
        vm.PaletteCommand.Execute();
        Assert.True(asked);

        Assert.Null(vm.Tip);
        await vm.StartAsync();
        await vm.StopAsync();
        Assert.NotNull(vm.Tip);
        var first = vm.Tip!.Id;
        vm.DismissTipCommand.Execute();
        Assert.NotEqual(first, vm.Tip?.Id);
        Assert.Contains(first, new UiState(Path.Combine(_dir.Path, "ui.json")).Current.DismissedTips);
    }

    [Fact]
    public void Palette_window_filters_and_the_tour_pages_through() => StaTest.Run(() =>
    {
        if (Application.Current!.Resources.MergedDictionaries.Count == 0)
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(ClickTrail.Presentation.Services.ThemeService.ControlsUri) });
        int ran = 0;
        var command = new Prism.Commands.DelegateCommand(() => ran++);
        var off = new Prism.Commands.DelegateCommand(() => { }, () => false);
        var palette = new CommandPaletteWindow(new[]
        {
            new PaletteEntry("Review", "Save as...", "Ctrl+S", command),
            new PaletteEntry("Review", "Copy the whole guide", "Ctrl+Shift+C", command),
            new PaletteEntry("Anywhere", "Not now", "", off),
        });
        Assert.Equal(2, palette.Visible.Count); // the disabled one is hidden
        palette.Close();

        var tour = new TourWindow();
        Assert.Equal(0, tour.Page);
        tour.Show(1);
        tour.Show(99);
        Assert.Equal(Tour.Pages.Count - 1, tour.Page);
        tour.Close();
    });
}
