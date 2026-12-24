using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Presentation.Views;
using Xunit;

namespace ClickTrail.Tests.Presentation;

internal sealed class FakeEditUi : IStepEditUi
{
    public StepEdit? NextStepEdit;
    public string? NextNote;
    public RecordingDetails? NextDetails;
    public string? NextNoteEdit { get; set; }
    /// <summary>The text under the step that the form was given.</summary>
    public ClickTrail.Core.Model.KeptText? ShownKept { get; private set; }
    public StepEdit? EditStep(int stepNumber, string description, string? note, ClickTrail.Core.Model.KeptText? kept = null) { ShownKept = kept; return NextStepEdit; }
    public string? EditNote(int stepNumber, string text) => NextNoteEdit;
    public string? AskNote(string heading) => NextNote;
    public RecordingDetails? EditDetails(RecordingDetails current) => NextDetails;
    /// <summary>What the person answers when asked which steps to keep; null cancels.</summary>
    public Func<StepsToKeep, StepsToKeep?> Keeps = _ => null;
    public StepsToKeep? AskStepsToKeep(StepsToKeep current, int count) => Keeps(current);
}

/// <summary>
/// Review editing through the view model, and an off-screen render of the review in every theme (catches missing
/// resources, broken bindings and invisible text). Set CT_SNAPSHOT_DIR to keep the PNGs for a visual check.
/// </summary>
public sealed class ReviewRenderingTests : IDisposable
{
    private readonly FakeRecordingService _rec = new();
    private readonly FakeMessages _messages = new();
    private readonly FakeEditUi _ui = new();
    private readonly TempDir _dir = new();
    private readonly RecorderViewModel _vm;

    public ReviewRenderingTests()
    {
        _vm = new RecorderViewModel(_rec, new InMemorySettingsService(), new FakeExporter(), new FileRecordingStore(_dir.Path), new FakeCapture(),
            new FakeCommentUi(), _messages, new FakeFiles(), new FakeDialogs(), new NullShell(), new FakeClock(), new FakeOverlay(), new FakeEditor(), _ui,
            new ClickTrail.Core.Editing.ReviewEditor()); // the fake recording service keeps sessions in memory only
    }

    public void Dispose() => _dir.Dispose();

    private async Task ReviewWithThreeStepsAsync()
    {
        await _vm.StartAsync();
        await _vm.StopAsync();
        var s = _rec.Session!;
        s.Steps[0].Description = "User left-clicked “Start” in Settings";
        s.Steps.Add(new RecordedStep { Number = 2, Description = "User pressed Ctrl+S in Example Editor", Action = ActionKind.KeyPress, KeyChord = "Ctrl+S", ScreenshotStatus = ScreenshotStatus.Disabled, Comment = "Saves the file" });
        s.Steps.Add(new RecordedStep { Number = 3, Description = "User double-clicked “Report.docx” in Example Files", ScreenshotStatus = ScreenshotStatus.Expired });
        _vm.SearchText = "";
        _vm.EditDetailsCommand.Execute(); // no-op (form returns null) but rebuilds nothing
        _ui.NextDetails = null;
        // Rebuild with the added steps.
        _vm.SearchText = " ";
        _vm.SearchText = "";
    }

    [Fact]
    public async Task Edit_move_note_details_undo_redo_and_search_through_the_view_model()
    {
        await ReviewWithThreeStepsAsync();
        Assert.Equal(3, _vm.ReviewSteps.Count);
        int focused = 0;
        _vm.StepFocusRequested += (_, n) => focused = n;

        _ui.NextStepEdit = new StepEdit("Open Settings", "Use the Start menu");
        Assert.True(_vm.EditStep(_vm.ReviewSteps[0]));
        Assert.Equal("Open Settings", _vm.ReviewSteps[0].Step.Description);
        Assert.Equal("Use the Start menu", _vm.ReviewSteps[0].Comment);
        Assert.True(_vm.CanUndo);

        Assert.True(_vm.MoveStep(_vm.ReviewSteps[2], -1));
        Assert.Equal(2, focused);
        Assert.StartsWith("User double-clicked", _vm.ReviewSteps[1].Step.Description);
        Assert.False(_vm.MoveUpCommand.CanExecute(_vm.ReviewSteps[0]));
        Assert.False(_vm.MoveDownCommand.CanExecute(_vm.ReviewSteps[2]));

        _ui.NextNote = "Close other apps first.";
        Assert.True(_vm.AddNote(null));
        Assert.True(_vm.ReviewSteps[0].IsNote);
        Assert.Equal("Step 1: Note", _vm.ReviewSteps[0].Header);
        Assert.False(_vm.ReviewSteps[0].ShowMissingScreenshot);
        Assert.Equal(4, _vm.ReviewSteps.Count);

        _ui.NextDetails = new RecordingDetails("Change a setting", "Docs", "How to change it.");
        Assert.True(_vm.EditDetails());
        var header = Assert.IsType<ReviewHeaderViewModel>(_vm.ReviewItems[0]);
        Assert.Equal("Change a setting", header.Title);
        Assert.True(header.HasIntroduction);

        _vm.SearchText = "example editor";
        Assert.Single(_vm.ReviewSteps);
        Assert.True(((ReviewHeaderViewModel)_vm.ReviewItems[0]).IsFiltered);
        _vm.SearchText = "";
        Assert.Equal(4, _vm.ReviewSteps.Count);

        Assert.True(_vm.Undo()); // details
        Assert.True(_vm.Undo()); // note
        Assert.True(_vm.Undo()); // move
        Assert.True(_vm.Undo()); // edit
        Assert.False(_vm.CanUndo);
        Assert.Equal("User left-clicked “Start” in Settings", _vm.ReviewSteps[0].Step.Description);
        Assert.True(_vm.Redo());
        Assert.Equal("Open Settings", _vm.ReviewSteps[0].Step.Description);
    }

    [Fact]
    public async Task Removal_is_undoable_and_cancelled_forms_change_nothing()
    {
        await ReviewWithThreeStepsAsync();
        _messages.YesNoAnswer = true;
        Assert.True(_vm.RemoveStep(_vm.ReviewSteps[1]));
        Assert.Equal(2, _vm.ReviewSteps.Count);
        Assert.True(_vm.Undo());
        Assert.Equal(3, _vm.ReviewSteps.Count);
        Assert.Equal("User pressed Ctrl+S in Example Editor", _vm.ReviewSteps[1].Step.Description);

        _ui.NextStepEdit = null;
        Assert.False(_vm.EditStep(_vm.ReviewSteps[0]));
        _ui.NextNote = null;
        Assert.False(_vm.AddNote(_vm.ReviewSteps[0]));
        Assert.Equal(3, _vm.ReviewSteps.Count);
    }

    [Fact]
    public async Task Redaction_clears_the_undo_history()
    {
        await ReviewWithThreeStepsAsync();
        _ui.NextStepEdit = new StepEdit("x", null);
        _vm.EditStep(_vm.ReviewSteps[0]);
        Assert.True(_vm.CanUndo);
        _messages.YesNoAnswer = true;
        Assert.True(await _vm.RedactAsync(_vm.ReviewSteps[0], new[] { new PixelRect(0, 0, 2, 2) }));
        Assert.False(_vm.CanUndo);
    }

    [Theory]
    [InlineData(ThemeVariant.Classic)]
    [InlineData(ThemeVariant.ModernLight)]
    [InlineData(ThemeVariant.ModernDark)]
    [InlineData(ThemeVariant.Contrast)]
    public async Task Review_renders_readably_in_every_theme(ThemeVariant variant)
    {
        await ReviewWithThreeStepsAsync();
        _ui.NextNote = "Tip: you can undo any edit with Ctrl+Z.";
        _vm.AddNote(_vm.ReviewSteps[0]);
        _ui.NextDetails = new RecordingDetails("Save a document", "ClickTrail docs", "A short guide made with ClickTrail.");
        _vm.EditDetails();

        StaTest.Run(() =>
        {
            if (Application.Current!.Resources.MergedDictionaries.Count == 0)
                Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(ThemeService.ControlsUri) });
            Snapshot(variant, "review", 980, 760, new ReviewView { DataContext = _vm });
        });
    }

    [Theory]
    [InlineData(ThemeVariant.Classic)]
    [InlineData(ThemeVariant.ModernLight)]
    [InlineData(ThemeVariant.ModernDark)]
    [InlineData(ThemeVariant.Contrast)]
    public void Settings_render_readably_in_every_theme(ThemeVariant variant) => StaTest.Run(() =>
    {
        if (Application.Current!.Resources.MergedDictionaries.Count == 0)
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(ThemeService.ControlsUri) });
        var view = new SettingsView
        {
            DataContext = new SettingsViewModel(new InMemorySettingsService(), new FakeFiles(), _messages),
        };
        Snapshot(variant, "settings", 660, 640, view);
    });

    [Theory]
    [InlineData(ThemeVariant.ModernLight, 1)]
    [InlineData(ThemeVariant.ModernLight, 2)]
    [InlineData(ThemeVariant.ModernDark, 2)]
    [InlineData(ThemeVariant.Classic, 2)]
    [InlineData(ThemeVariant.ModernLight, 3)]
    [InlineData(ThemeVariant.ModernLight, 4)]
    [InlineData(ThemeVariant.ModernLight, 5)]
    [InlineData(ThemeVariant.ModernDark, 0)]
    [InlineData(ThemeVariant.ModernLight, 7)]
    [InlineData(ThemeVariant.Classic, 7)]
    public void Every_settings_page_renders(ThemeVariant variant, int page) => StaTest.Run(() =>
    {
        if (Application.Current!.Resources.MergedDictionaries.Count == 0)
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(ThemeService.ControlsUri) });
        var vm = new SettingsViewModel(new InMemorySettingsService(), new FakeFiles(), _messages, voiceModel: new FakeModel("383 MB") { IsInstalled = true }, speech: new FakeModel())
            { SelectedPage = page, Scope = ClickTrail.Core.Settings.RecordScope.OneApp, ScopeApp = "editor" };
        Snapshot(variant, "settings-page" + page, 660, 640, new SettingsView { DataContext = vm });
    });

    [Theory]
    [InlineData(ThemeVariant.ModernLight)]
    [InlineData(ThemeVariant.ModernDark)]
    [InlineData(ThemeVariant.Contrast)]
    public void Shortcuts_page_renders_in_every_theme(ThemeVariant variant) => StaTest.Run(() =>
    {
        if (Application.Current!.Resources.MergedDictionaries.Count == 0)
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(ThemeService.ControlsUri) });
        var settings = new InMemorySettingsService();
        settings.TryUpdate(settings.Current with { Keys = new Dictionary<string, string> { ["main.save"] = "Ctrl+B", ["main.find"] = "" } });
        var page = new ShortcutsViewModel(settings);
        page.Keys.Rows.First(r => r.Title == "Settings").ChangeCommand.Execute();
        Snapshot(variant, "shortcuts", 880, 780, new ShortcutsView { DataContext = page }, () =>
        {
            // The list has a data context of its own, which is only looked up when the program has a moment.
            var frame = new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        });
        page.OnDialogClosed();
    });

    [Theory]
    [InlineData(ThemeVariant.ModernLight)]
    [InlineData(ThemeVariant.ModernDark)]
    [InlineData(ThemeVariant.Contrast)]
    [InlineData(ThemeVariant.Classic)]
    public void Image_editor_renders_its_tools_and_a_live_preview(ThemeVariant variant)
    {
        var path = Path.Combine(_dir.Path, "shot.png");
        using (var frame = ClickTrail.Core.Imaging.CapturedFrame.Allocate(new ClickTrail.Core.Model.PixelRect(0, 0, 900, 420)))
        {
            for (int i = 0; i < frame.Pixels.Length; i += 4) { frame.Pixels[i] = 235; frame.Pixels[i + 1] = 225; frame.Pixels[i + 2] = 215; frame.Pixels[i + 3] = 255; }
            using var s = File.Create(path);
            new ClickTrail.Windows.WicPngEncoder().EncodePng(frame, s);
        }
        StaTest.Run(() =>
        {
            if (Application.Current!.Resources.MergedDictionaries.Count == 0)
                Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(ThemeService.ControlsUri) });
            var step = new StepViewModel(new ClickTrail.Core.Model.RecordedStep
            {
                Number = 1, Description = "User left-clicked “Save”", ScreenshotFile = "x", ScreenshotStatus = ClickTrail.Core.Model.ScreenshotStatus.Captured,
            }, () => path);
            var vm = new ScreenshotViewerViewModel(new[] { step }, step, (_, _) => Task.FromResult(true), false,
                (_, _) => Task.FromResult(true), EditTool.Arrow);
            var window = new ScreenshotViewerWindow(vm);
            var content = (FrameworkElement)window.Content;
            window.Content = null;
            content.DataContext = vm;
            vm.AddMark(60, 60, 300, 180, 900, 420);
            vm.Tool = EditTool.Number;
            vm.AddMark(340, 200, 340, 200, 900, 420);
            vm.Tool = EditTool.Hide;
            vm.AddMark(500, 60, 700, 110, 900, 420);
            vm.Tool = EditTool.Text;
            vm.CalloutText = "Saves the file";
            vm.AddMark(380, 220, 380, 220, 900, 420);
            Snapshot(variant, "editor", 1000, 600, content);
            window.Close();
        });
    }

    [Fact]
    public void Shortcut_catalog_covers_every_key_binding_of_the_main_window()
    {
        var keys = ShortcutCatalog.All.Select(s => s.Keys).ToList();
        foreach (var expected in new[] { "Alt+A", "Alt+U", "Alt+S", "Alt+O", "Alt+C", "Ctrl+S", "Ctrl+Z", "Ctrl+F", "Ctrl+,", "Ctrl+/", "F1" })
            Assert.Contains(keys, k => k.Split(" or ").Contains(expected) || k == expected);
        Assert.Equal(ShortcutCatalog.All.Count, ShortcutCatalog.All.Select(s => s.Action).Distinct().Count());
    }

    /// <summary>
    /// Renders an element with the same dictionaries the app merges for the variant — including the WPF Fluent theme
    /// for the modern variants — and checks it is not blank. Saves a PNG when CT_SNAPSHOT_DIR is set.
    /// </summary>
    /// <param name="settle">Done between laying out and drawing, for what comes in the background.</param>
    /// <summary>
    /// The room in a window on a small screen (1366 by 768) with text of twice the size. Every window is looked through in it as well:
    /// what does not fit must scroll.
    /// </summary>
    internal static readonly Size Little = new(675, 344);

    /// <param name="little">False for what is no window of its own, such as signs next to each other.</param>
    internal static void Snapshot(ThemeVariant variant, string name, int width, int height, FrameworkElement content, Action? settle = null, bool light = false, bool little = true)
    {
        var host = new Border { Width = width, Height = height > 0 ? height : double.NaN };
        host.SetResourceReference(Border.BackgroundProperty, "DialogBackgroundBrush");
        Dressed.Dress(host, variant, light);
        host.Child = content;
        if (height <= 0)
        {
            // As high as what it shows, and at most as high as the minus says.
            double most = height == 0 ? double.PositiveInfinity : -height;
            for (int round = 0; round < 2; round++)
            {
                host.Measure(new Size(width, most));
                host.Arrange(new Rect(host.DesiredSize));
                host.UpdateLayout();
                Dressed.Settle(host, variant);
            }
            settle?.Invoke();
            host.Measure(new Size(width, most));
            host.Height = height = (int)Math.Ceiling(Math.Min(most, host.DesiredSize.Height));
        }
        host.Measure(new Size(width, height));
        host.Arrange(new Rect(0, 0, width, height));
        host.UpdateLayout();
        Dressed.Settle(host, variant);
        if (settle is not null)
        {
            settle();
            host.UpdateLayout();
            Dressed.Settle(host, variant);
        }
        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(host);
        AccessAudit.Look(host, $"{name} ({variant})");

        var px = new byte[width * height * 4];
        rtb.CopyPixels(px, width * 4, 0);
        var colours = new HashSet<int>();
        for (int i = 0; i < px.Length; i += 4 * 7) colours.Add(BitConverter.ToInt32(px, i));
        Assert.True(colours.Count > 8, $"{variant} {name}: rendered almost blank ({colours.Count} colours)");

        Keep(rtb, $"{name}-{variant}.png");
        if (!little || width <= Little.Width && height <= Little.Height) return;
        // A window of its own height, such as the recording bar, grows with what it holds.
        (host.Width, host.Height) = (Math.Min(width, Little.Width), double.NaN);
        host.Measure(new Size(host.Width, double.PositiveInfinity));
        host.Height = Math.Min(Little.Height, Math.Max(height, height < Little.Height ? Math.Ceiling(host.DesiredSize.Height) : 0));
        host.Measure(Little);
        host.Arrange(new Rect(0, 0, host.Width, host.Height));
        host.UpdateLayout();
        Dressed.Settle(host, variant);
        AccessAudit.Look(host, $"{name} in little room ({variant})");
        var small = new RenderTargetBitmap((int)host.Width, (int)host.Height, 96, 96, PixelFormats.Pbgra32);
        small.Render(host);
        Keep(small, $"{name}-little-{variant}.png");
    }

    internal static void Keep(BitmapSource picture, string file)
    {
        var dir = Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(picture));
        using var fs = File.Create(Path.Combine(dir, file));
        enc.Save(fs);
    }
}
