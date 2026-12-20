using System.IO;
using System.Windows;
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
/// Draws the review the way a person sees it after a recording, with real step pictures marked as the recorder marks
/// them, for the README: in the light and the dark theme, at twice the size so the text is sharp. It runs only when
/// CT_README_DIR names the folder to write to and CT_README_SCREEN names a 1920 x 1080 picture of a program's window
/// (at 160, 90, 1600 x 900) to use for the steps.
/// </summary>
public sealed class ReadmePicturesTool : IDisposable
{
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

    [Fact]
    public async Task Review_pictures_for_the_readme()
    {
        if (Environment.GetEnvironmentVariable("CT_README_DIR") is not { Length: > 0 } outDir
            || Environment.GetEnvironmentVariable("CT_README_SCREEN") is not { Length: > 0 } screen || !File.Exists(screen)) return;
        await _vm.StartAsync();
        await _vm.StopAsync();
        var session = _rec.Session!;
        var folder = _store.SessionFolder(session.Id);
        Directory.CreateDirectory(folder);
        var window = new PixelRect(160, 90, 1600, 900);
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
            int hidden = Marked(screen, steps[i].Target, new PixelRect(604, 624, 404, 42), window, Path.Combine(folder, file));
            session.Steps.Add(new RecordedStep
            {
                Number = i + 1, Timestamp = started.AddSeconds(4 * i), Elapsed = TimeSpan.FromSeconds(4 * i), Action = ActionKind.LeftClick,
                Description = $"User left-clicked “{steps[i].Name}” in Team Tasks", ApplicationName = "Team Tasks", TargetName = steps[i].Name,
                TargetBounds = steps[i].Target, ScreenshotFile = file, ScreenshotBounds = window, ScreenshotStatus = ScreenshotStatus.Captured,
                Comment = steps[i].Comment, RedactedAreas = hidden,
            });
        }
        session.EndedAt = started.AddSeconds(12);
        _ui.NextDetails = new RecordingDetails("Change your email address", "Team Tasks help desk", "Three clicks, recorded with ClickTrail.");
        _vm.EditDetails();
        _vm.SearchText = " ";
        _vm.SearchText = "";
        Assert.Equal(3, _vm.ReviewSteps.Count);
        Assert.All(_vm.ReviewSteps, s => Assert.True(s.HasScreenshot));

        StaTest.Run(() =>
        {
            if (Application.Current!.Resources.MergedDictionaries.Count == 0)
                Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(ThemeService.ControlsUri) });
            foreach (var variant in new[] { ThemeVariant.ModernLight, ThemeVariant.ModernDark })
                Save(variant, new ReviewView { DataContext = _vm }, 1000, 1120, Path.Combine(outDir, $"review-{(variant == ThemeVariant.ModernDark ? "dark" : "light")}.png"));
        });
    }

    /// <summary>
    /// The window's part of the screen, with the clicked control marked by the recorder's own highlight and an area hidden
    /// by its redaction. Returns how many areas were hidden.
    /// </summary>
    private static int Marked(string screen, PixelRect target, PixelRect hide, PixelRect window, string path)
    {
        var source = new FormatConvertedBitmap(BitmapFrame.Create(new Uri(screen), BitmapCreateOptions.None, BitmapCacheOption.OnLoad), PixelFormats.Bgra32, null, 0);
        int w = source.PixelWidth, h = source.PixelHeight, stride = w * 4;
        var pixels = System.Buffers.ArrayPool<byte>.Shared.Rent(stride * h);   // the frame gives it back when it is done
        source.CopyPixels(pixels, stride, 0);
        using var frame = new CapturedFrame(new PixelRect(0, 0, w, h), w, h, stride, pixels);
        FrameAnnotator.DrawRectangle(frame, target);
        int hidden = ClickTrail.Core.Editing.Redaction.Apply(frame, new[] { hide });
        var shot = new CroppedBitmap(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, frame.Pixels, stride),
            new Int32Rect(window.X, window.Y, window.Width, window.Height));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(shot));
        using var fs = File.Create(path);
        png.Save(fs);
        return hidden;
    }

    /// <summary>Renders the view with the dictionaries the app merges for the theme, at twice the size, and saves it.</summary>
    private static void Save(ThemeVariant variant, FrameworkElement content, int width, int height, string path)
    {
        var (metrics, palette) = ThemeService.DictionariesFor(variant);
        var host = new System.Windows.Controls.Border { Width = width, Height = height };
        host.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "DialogBackgroundBrush");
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
        var rtb = new RenderTargetBitmap(width * 2, height * 2, 192, 192, PixelFormats.Pbgra32);
        rtb.Render(host);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        png.Save(fs);
    }
}
