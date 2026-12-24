using System.IO;
using System.Windows;
using System.Windows.Documents;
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

/// <summary>
/// Draws the app the way a person sees it after a recording, with real step pictures marked as the recorder marks
/// them, for the README and the tutorial, at twice the size so the text is sharp. Each picture tool runs only when its
/// folder is named (CT_README_DIR, CT_TUTORIAL_DIR) and, for pictures with steps, CT_README_SCREEN names a 1920 x 1080
/// picture of a program's window (at 160, 90, 1600 x 900) to use for them.
/// </summary>
public sealed class ReadmePicturesTool : IDisposable
{
    private static readonly PixelRect Window = new(160, 90, 1600, 900);
    private static readonly PixelRect Key = new(604, 624, 404, 42);

    private readonly FakeRecordingService _rec = new();
    private readonly FakeEditUi _ui = new();
    private readonly TempDir _dir = new();
    private readonly FileRecordingStore _store;
    private readonly RecorderViewModel _vm;

    public ReadmePicturesTool()
    {
        _store = new FileRecordingStore(_dir.Path);
        _vm = new RecorderViewModel(_rec, new InMemorySettingsService(), new FakeExporter(), _store, new FakeCapture(),
            new FakeCommentUi(), new FakeMessages(), new FakeFiles(), new FakeDialogs(), new NullShell(), new FakeClock(), new FakeOverlay(), new FakeEditor(), _ui,
            new ClickTrail.Core.Editing.ReviewEditor());
    }

    public void Dispose() => _dir.Dispose();

    /// <summary>The review in the light and the dark theme, the access key already hidden.</summary>
    [Fact]
    public async Task Review_pictures_for_the_readme()
    {
        if (Environment.GetEnvironmentVariable("CT_README_DIR") is not { Length: > 0 } outDir
            || Environment.GetEnvironmentVariable("CT_README_SCREEN") is not { Length: > 0 } screen || !File.Exists(screen)) return;
        await RecordedAsync(screen, hideKey: true);
        Assert.All(_vm.ReviewSteps, s => Assert.True(s.HasScreenshot));

        StaTest.Run(() =>
        {
            AddControls();
            foreach (var variant in new[] { ThemeVariant.ModernLight, ThemeVariant.ModernDark })
                Save(variant, new ReviewView { DataContext = _vm }, 1000, 1120, Path.Combine(outDir, $"review-{(variant == ThemeVariant.ModernDark ? "dark" : "light")}.png"));
        });
    }

    /// <summary>
    /// For the step-by-step tutorial: the Video page of Settings with the tutorial style chosen, the Redact tool with a
    /// box drawn over the access key, the recording (key hidden) saved as a project to make the video from, and a plain
    /// screenshot of the window (key hidden) for a video made from screenshots.
    /// </summary>
    [Fact]
    public async Task Pictures_for_the_tutorial()
    {
        if (Environment.GetEnvironmentVariable("CT_TUTORIAL_DIR") is not { Length: > 0 } outDir) return;
        StaTest.Run(() =>
        {
            AddControls();
            var settings = new SettingsViewModel(new InMemorySettingsService(), new FakeFiles(), new FakeMessages(), narrator: new NaturalVoiceNames(),
                voiceModel: new FakeModel("334 MB") { IsInstalled = true }, speech: new FakeModel());
            settings.SelectedPage = 4;
            settings.VideoStyle = nameof(ClickTrail.Core.Video.VideoStyle.Tutorial);
            settings.Narrate = true;
            settings.ClickSounds = true;
            settings.Voice = NaturalVoiceNames.Names[0];
            Save(ThemeVariant.ModernLight, new SettingsView { DataContext = settings }, 680, 720, Path.Combine(outDir, "settings-video.png"));
        });

        if (Environment.GetEnvironmentVariable("CT_README_SCREEN") is not { Length: > 0 } screen || !File.Exists(screen)) return;
        var session = await RecordedAsync(screen, hideKey: false);

        StaTest.Run(() =>
        {
            AddControls();
            var steps = _vm.ReviewSteps;
            var viewer = new ScreenshotViewerViewModel(steps, steps[1], redact: (_, _) => Task.FromResult(true), startRedacting: true);
            var window = new ScreenshotViewerWindow(viewer);
            var content = (FrameworkElement)window.Content;
            window.Content = null;
            foreach (var key in window.Resources.Keys) content.Resources[key] = window.Resources[key];
            content.DataContext = viewer;
            content.SetResourceReference(TextElement.FontFamilyProperty, "UiFontFamily");
            content.SetResourceReference(TextElement.FontSizeProperty, "UiFontSize");
            Save(ThemeVariant.ModernLight, content, 1000, 720, Path.Combine(outDir, "redact.png"), "ReviewBackgroundBrush", () =>
            {
                // The box a person drags over the key, in the displayed picture's coordinates.
                var canvas = window.RedactionCanvas;
                double sx = canvas.ActualWidth / Window.Width, sy = canvas.ActualHeight / Window.Height;
                window.AddRedaction(new Point((Key.X - Window.X - 8) * sx, (Key.Y - Window.Y - 4) * sy),
                    new Point((Key.X + Key.Width - Window.X + 8) * sx, (Key.Y + Key.Height - Window.Y + 4) * sy));
            });
            window.Close();
        });

        // The key is hidden, as the person does before sharing, and the recording is saved as a project.
        var folder = _store.SessionFolder(session.Id);
        foreach (var step in session.Steps)
            step.RedactedAreas = Marked(screen, step.TargetBounds!.Value, Key, Window, Path.Combine(folder, step.ScreenshotFile!));
        var project = await new ClickTrail.Export.RecordingExporter(_store).ExportAsync(new ClickTrail.Export.ExportRequest(
            session, Path.Combine(outDir, "change-email.ctrail"), ClickTrail.Export.ExportFormat.Project, OverwriteConfirmed: true));
        Assert.True(File.Exists(project.OutputPath));

        // A plain screenshot of the window, the key hidden and no click marked, for a video made from screenshots.
        Assert.Equal(1, Marked(screen, null, Key, Window, Path.Combine(outDir, "settings.png")));
    }

    /// <summary>
    /// For the short intro video: the toolbar before a recording and while it records, drawn from the app's own main
    /// window (CT_INTRO_DIR).
    /// </summary>
    [Fact]
    public async Task Pictures_for_the_intro()
    {
        if (Environment.GetEnvironmentVariable("CT_INTRO_DIR") is not { Length: > 0 } outDir) return;
        var recording = new RecorderViewModel(new FakeRecordingService(), new InMemorySettingsService(), new FakeExporter(), _store, new FakeCapture(),
            new FakeCommentUi(), new FakeMessages(), new FakeFiles(), new FakeDialogs(), new NullShell(), new FakeClock(), new FakeOverlay(), new FakeEditor(),
            new FakeEditUi(), new ClickTrail.Core.Editing.ReviewEditor());
        await recording.StartAsync();
        Assert.True(recording.IsRecordingOrPaused);
        StaTest.Run(() =>
        {
            AddControls();
            Toolbar(_vm, Path.Combine(outDir, "toolbar-idle.png"));
            Toolbar(recording, Path.Combine(outDir, "toolbar-recording.png"));
        });
        // The pretend recording is left as it is: stopping it would update a window that belongs to the drawing thread.
    }

    /// <summary>The main window's toolbar as it is now, at twice the size.</summary>
    private static void Toolbar(RecorderViewModel vm, string path)
    {
        var window = new MainWindow(vm);
        var bar = (FrameworkElement)window.FindName("Toolbar");
        ((System.Windows.Controls.Panel)bar.Parent).Children.Remove(bar);
        foreach (var key in window.Resources.Keys) bar.Resources[key] = window.Resources[key];
        bar.DataContext = vm;
        bar.SetResourceReference(TextElement.FontFamilyProperty, "UiFontFamily");
        bar.SetResourceReference(TextElement.FontSizeProperty, "UiFontSize");
        Save(ThemeVariant.ModernLight, bar, 600, 52, path, "ToolbarBackgroundBrush");
    }

    /// <summary>
    /// Three clicks in the program's window (Profile, the Email box with a note, and Save), each screenshot marked as the
    /// recorder marks it, with the access key hidden by the app's redaction or left as it was recorded; then the review.
    /// </summary>
    private async Task<RecordingSession> RecordedAsync(string screen, bool hideKey)
    {
        await _vm.StartAsync();
        await _vm.StopAsync();
        var session = _rec.Session!;
        var folder = _store.SessionFolder(session.Id);
        Directory.CreateDirectory(folder);
        var steps = new (string Name, PixelRect Target, string? Comment)[]
        {
            ("Profile", new PixelRect(180, 176, 320, 52), null),
            ("Email", new PixelRect(590, 474, 760, 64), "Type the new address here."),
            ("Save", new PixelRect(1190, 860, 160, 60), null),
        };
        session.Steps.Clear();
        var started = DateTimeOffset.Now;
        for (int i = 0; i < steps.Length; i++)
        {
            var file = $"screenshots/step-{i + 1:0000}.png";
            // The access key is hidden with the app's own redaction (solid black, its safe default), as a person would before sharing.
            int hidden = Marked(screen, steps[i].Target, hideKey ? Key : null, Window, Path.Combine(folder, file));
            session.Steps.Add(new RecordedStep
            {
                Number = i + 1, Timestamp = started.AddSeconds(4 * i), Elapsed = TimeSpan.FromSeconds(4 * i), Action = ActionKind.LeftClick,
                Description = $"User left-clicked “{steps[i].Name}” in Team Tasks", ApplicationName = "Team Tasks", TargetName = steps[i].Name,
                TargetBounds = steps[i].Target, Pointer = new PixelPoint(steps[i].Target.X + steps[i].Target.Width / 2, steps[i].Target.Y + steps[i].Target.Height / 2),
                ScreenshotFile = file, ScreenshotBounds = Window, ScreenshotStatus = ScreenshotStatus.Captured,
                Comment = steps[i].Comment, RedactedAreas = hidden,
            });
        }
        session.EndedAt = started.AddSeconds(12);
        _ui.NextDetails = new RecordingDetails("Change your email address", "Team Tasks help desk", "Three clicks, recorded with ClickTrail.");
        _vm.EditDetails();
        _vm.SearchText = " ";
        _vm.SearchText = "";
        Assert.Equal(3, _vm.ReviewSteps.Count);
        return session;
    }

    private static void AddControls()
    {
        if (Application.Current!.Resources.MergedDictionaries.Count == 0)
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(ThemeService.ControlsUri) });
    }

    /// <summary>
    /// The window's part of the screen, with the clicked control (if given) marked by the recorder's own highlight and, if
    /// given, an area hidden by its redaction. Returns how many areas were hidden.
    /// </summary>
    private static int Marked(string screen, PixelRect? target, PixelRect? hide, PixelRect window, string path)
    {
        var source = new FormatConvertedBitmap(BitmapFrame.Create(new Uri(screen), BitmapCreateOptions.None, BitmapCacheOption.OnLoad), PixelFormats.Bgra32, null, 0);
        int w = source.PixelWidth, h = source.PixelHeight, stride = w * 4;
        var pixels = System.Buffers.ArrayPool<byte>.Shared.Rent(stride * h);   // the frame gives it back when it is done
        source.CopyPixels(pixels, stride, 0);
        using var frame = new CapturedFrame(new PixelRect(0, 0, w, h), w, h, stride, pixels);
        if (target is { } clicked) FrameAnnotator.DrawRectangle(frame, clicked);
        int hidden = hide is { } area ? ClickTrail.Core.Editing.Redaction.Apply(frame, new[] { area }) : 0;
        var shot = new CroppedBitmap(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, frame.Pixels, stride),
            new Int32Rect(window.X, window.Y, window.Width, window.Height));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(shot));
        using var fs = File.Create(path);
        png.Save(fs);
        return hidden;
    }

    /// <summary>
    /// Renders the view with the dictionaries the app merges for the theme, at twice the size, and saves it. A step after
    /// layout can add what needs the view's size (such as a box drawn on a picture); the view is laid out again after it.
    /// </summary>
    private static void Save(ThemeVariant variant, FrameworkElement content, int width, int height, string path,
        string background = "DialogBackgroundBrush", Action? afterLayout = null)
    {
        var (metrics, palette) = ThemeService.DictionariesFor(variant);
        var host = new System.Windows.Controls.Border { Width = width, Height = height };
        host.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, background);
        var fluent = variant == ThemeVariant.ModernDark ? "Fluent.Dark.xaml" : "Fluent.Light.xaml";
        host.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/PresentationFramework.Fluent;component/Themes/" + fluent),
        });
        host.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(ThemeService.ControlsUri) });
        host.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = metrics });
        host.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = palette });
        host.Child = content;
        host.Measure(new Size(width, height));
        host.Arrange(new Rect(0, 0, width, height));
        host.UpdateLayout();
        if (afterLayout is not null) { afterLayout(); host.UpdateLayout(); }
        var rtb = new RenderTargetBitmap(width * 2, height * 2, 192, 192, PixelFormats.Pbgra32);
        rtb.Render(host);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        png.Save(fs);
    }

    /// <summary>The natural voices' names, so the Video page shows the app's own voices and not the ones of this computer.</summary>
    private sealed class NaturalVoiceNames : ClickTrail.Core.Video.INarrator
    {
        public static readonly string[] Names = { "Heart (natural, American, female)", "Alpha (natural, Indian, female)", "Psi (natural, Indian, male)" };
        public bool IsAvailable => true;
        public IReadOnlyList<string> Voices => Names;
        public Task<ClickTrail.Core.Video.PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default) =>
            Task.FromResult<ClickTrail.Core.Video.PcmAudio?>(null);
    }
}
