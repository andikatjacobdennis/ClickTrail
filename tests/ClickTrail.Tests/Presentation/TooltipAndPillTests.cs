using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ClickTrail.Core.State;
using ClickTrail.Presentation.Controls;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.Views;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>The balloon tooltips and the pill that stands in for the recorder window.</summary>
public class TooltipAndPillTests
{
    [Theory]
    [InlineData(RecorderState.Recording, true)]
    [InlineData(RecorderState.Paused, true)]
    [InlineData(RecorderState.Commenting, true)]   // Comment on the pill must not bring the full window back
    [InlineData(RecorderState.Finalizing, false)]
    [InlineData(RecorderState.Review, false)]
    [InlineData(RecorderState.Idle, false)]
    [InlineData(RecorderState.Faulted, false)]
    public void The_pill_stays_until_the_recording_stops(RecorderState state, bool keeps) =>
        Assert.Equal(keeps, MainWindow.KeepsPill(state));

    [Fact]
    public void Previous_is_greyed_out_on_the_first_step_and_Next_on_the_last()
    {
        var steps = Enumerable.Range(1, 3)
            .Select(n => new ClickTrail.Presentation.ViewModels.StepViewModel(new ClickTrail.Core.Model.RecordedStep { Number = n, Description = "d" }, () => null))
            .ToList();
        ClickTrail.Presentation.ViewModels.RecorderViewModel.MarkNeighbours(steps);
        Assert.Equal(new[] { false, true, true }, steps.Select(s => s.HasPrevious));
        Assert.Equal(new[] { true, true, false }, steps.Select(s => s.HasNext));

        // A search that shows only the middle step: it is both first and last.
        ClickTrail.Presentation.ViewModels.RecorderViewModel.MarkNeighbours(new[] { steps[1] });
        Assert.False(steps[1].HasPrevious);
        Assert.False(steps[1].HasNext);
    }

    [Fact]
    public void Tooltips_show_on_greyed_out_controls_and_stay_long_enough_to_read()
    {
        StaTest.Run(() =>
        {
            Tip.ConfigureDefaults();
            Tip.ConfigureDefaults(); // twice is harmless
            var button = new Button { IsEnabled = false };
            Assert.True(ToolTipService.GetShowOnDisabled(button));
            Assert.True(ToolTipService.GetShowDuration(button) >= Tip.ShowMilliseconds);
            Assert.Equal(Tip.DelayMilliseconds, ToolTipService.GetInitialShowDelay(button));
            Assert.True(ToolTipService.GetShowOnDisabled(new System.Windows.Documents.Hyperlink()));
        });
    }

    private static ResourceDictionary Theme(ThemeVariant variant)
    {
        if (!UriParser.IsKnownScheme("pack")) _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        var (metrics, palette) = ThemeService.DictionariesFor(variant);
        var theme = new ResourceDictionary();
        theme.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/ClickTrail.Presentation;component/Themes/Controls.xaml") });
        theme.MergedDictionaries.Add(new ResourceDictionary { Source = metrics });
        theme.MergedDictionaries.Add(new ResourceDictionary { Source = palette });
        return theme;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }

    /// <summary>Lays out a tooltip for a control the way the tooltip service does, without opening a window.</summary>
    private static ToolTip Balloon(FrameworkElement owner, string text, ThemeVariant variant = ThemeVariant.ModernLight)
    {
        var theme = Theme(variant);
        var tip = new ToolTip { Content = text, PlacementTarget = owner, Resources = theme, Style = (Style)theme[typeof(ToolTip)] };
        tip.ApplyTemplate();
        // Some bindings in a template finish on the dispatcher: let it run once.
        tip.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => { }));
        tip.Measure(new Size(800, 600));
        tip.Arrange(new Rect(tip.DesiredSize));
        tip.UpdateLayout();
        return tip;
    }

    /// <summary>Shown: the element and everything between it and the tooltip are visible.</summary>
    private static bool Shown(DependencyObject e, ToolTip tip)
    {
        for (var d = e; d is not null && !ReferenceEquals(d, tip); d = VisualTreeHelper.GetParent(d))
            if (d is UIElement u && u.Visibility != Visibility.Visible) return false;
        return true;
    }

    [Fact]
    public void A_tooltip_shows_the_title_the_shortcut_and_the_explanation()
    {
        StaTest.Run(() =>
        {
            var button = new Button { Content = "Save" };
            Tip.SetTitle(button, "Save the guide");
            Tip.SetShortcut(button, "Ctrl+S");
            var tip = Balloon(button, "Choose a format: a document, a web page, a video or a project.");
            var shown = Descendants<TextBlock>(tip).Where(t => Shown(t, tip)).Select(t => t.Text).ToList();
            Assert.Contains("Save the guide", shown);
            Assert.Contains("Ctrl+S", shown);
            Assert.Contains(shown, t => t.StartsWith("Choose a format", StringComparison.Ordinal));
            Assert.True(Descendants<TextBlock>(tip).Single(t => t.Text.StartsWith("Choose", StringComparison.Ordinal)).TextWrapping == TextWrapping.Wrap,
                "long explanations must wrap inside the balloon");
            Assert.True(Descendants<Border>(tip).First().CornerRadius.TopLeft >= 6, "the balloon has rounded corners");
        });
    }

    [Fact]
    public void A_plain_tooltip_shows_only_its_text()
    {
        StaTest.Run(() =>
        {
            var tip = Balloon(new Button { Content = "Copy" }, "Copy the whole guide");
            var shown = Descendants<TextBlock>(tip).Where(t => Shown(t, tip) && t.Text.Length > 0).Select(t => t.Text).ToList();
            Assert.Equal(new[] { "Copy the whole guide" }, shown);
        });
    }

    [Theory]
    [InlineData(ThemeVariant.ModernLight)]
    [InlineData(ThemeVariant.ModernDark)]
    public void Tooltip_text_is_easy_to_read(ThemeVariant variant)
    {
        StaTest.Run(() =>
        {
            var theme = Theme(variant);
            static double Lin(byte v) { double s = v / 255.0; return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
            static double Lum(Color c) => 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
            double Contrast(string fg, string bg)
            {
                double a = Lum(((SolidColorBrush)theme[fg]).Color), b = Lum(((SolidColorBrush)theme[bg]).Color);
                return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
            }
            Assert.True(Contrast("ToolTipTextBrush", "ToolTipBackgroundBrush") > 7);
            Assert.True(Contrast("ToolTipMutedTextBrush", "ToolTipKeyBackgroundBrush") > 4.5);
        });
    }
    private sealed class TextClipboard : IClipboardService
    {
        public string? Text;
        public bool SetGuide(string html, string text) => true;
        public bool SetStep(System.Windows.Media.Imaging.BitmapSource? image, string html, string text) => true;
        public bool SetText(string text) { Text = text; return true; }
    }

    private sealed class WebShell : IShellService
    {
        public List<string> Pages { get; } = new();
        public bool Works = true;
        public bool OpenHelp() => Works;
        public bool OpenWebPage(string url) { Pages.Add(url); return Works; }
        public void OpenFile(string path) { }
        public void ShowInFolder(string path) { }
        public bool Run(string program, string arguments) => true;
    }

    [Fact]
    public void About_shows_the_version_copies_it_and_opens_only_the_project_pages()
    {
        var shell = new WebShell();
        var clipboard = new TextClipboard();
        var messages = new FakeMessages();
        var about = new ClickTrail.Presentation.ViewModels.AboutViewModel(shell, clipboard, messages);

        Assert.Matches(@"^Version \d+\.\d+\.\d+ · (64|32)-bit$", about.Version);
        Assert.StartsWith("©", about.Copyright, StringComparison.Ordinal);
        Assert.DoesNotContain("(c)", about.Copyright, StringComparison.OrdinalIgnoreCase);

        about.CopyVersionCommand.Execute();
        Assert.Equal(about.VersionInfo, clipboard.Text);
        Assert.Contains(about.VersionNumber, clipboard.Text, StringComparison.Ordinal);
        Assert.Equal("Copied.", about.CopyStatus);

        about.OpenLinkCommand.Execute(ClickTrail.Presentation.ViewModels.ProjectLinks.Problems);
        about.OpenLinkCommand.Execute("https://example.com/elsewhere");   // not one of ours: never opened
        Assert.Equal(new[] { ClickTrail.Presentation.ViewModels.ProjectLinks.Problems }, shell.Pages);
        Assert.All(new[] { about.HomeLink, about.ProblemsLink, about.LatestLink }, l => Assert.StartsWith("https://", l, StringComparison.Ordinal));

        shell.Works = false;
        about.OpenHelpCommand.Execute();
        Assert.Contains(messages.Errors, e => e.Contains("user guide", StringComparison.Ordinal));
    }

    [Fact]
    public void Web_pages_open_only_over_https()
    {
        var shell = new ShellService();
        Assert.False(shell.OpenWebPage("http://example.com"));
        Assert.False(shell.OpenWebPage("file:///C:/Windows/notepad.exe"));
        Assert.False(shell.OpenWebPage("not a link"));
    }

    [Fact]
    public void The_about_icon_is_the_sharpest_size() => StaTest.Run(() =>
    {
        var icon = AboutView.LargestIcon();
        Assert.NotNull(icon);
        Assert.Equal(256, icon!.PixelWidth);
    });
}

public class TourTests
{
    [Theory]
    [InlineData(0, 5, "\u25CF\u25CB\u25CB\u25CB\u25CB   Page 1 of 5")]
    [InlineData(2, 5, "\u25CF\u25CF\u25CF\u25CB\u25CB   Page 3 of 5")]
    [InlineData(4, 5, "\u25CF\u25CF\u25CF\u25CF\u25CF   Page 5 of 5")]
    [InlineData(0, 1, "")]
    public void The_tour_says_which_page_you_are_on(int page, int count, string expected) =>
        Assert.Equal(expected, TourWindow.Progress(page, count));

    [Fact]
    public void Tour_headings_carry_no_numbers_that_could_disagree_with_the_page_count() =>
        Assert.All(ClickTrail.Presentation.ViewModels.Tour.Pages, p => Assert.False(char.IsDigit(p.Title[0]), p.Title));
}

public class HelpPageTests
{
    private static string Help()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "ClickTrail.App", "Help", "ClickTrailHelp.html");
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        throw new FileNotFoundException("ClickTrailHelp.html");
    }

    [Fact]
    public void The_user_guide_lists_every_keyboard_shortcut_the_app_lists()
    {
        var html = Help();
        foreach (var s in ClickTrail.Presentation.ViewModels.ShortcutCatalog.All)
        {
            var keys = System.Text.RegularExpressions.Regex.Replace(s.Keys, @"\s*\(.*\)", "");
            foreach (var key in keys.Split(new[] { " or ", " / " }, StringSplitOptions.TrimEntries))
                Assert.Contains("<kbd>" + key + "</kbd>", html, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Every_contents_link_leads_to_a_section_and_the_old_button_names_are_gone()
    {
        var html = Help();
        var links = System.Text.RegularExpressions.Regex.Matches(html, "href=\"#([a-z0-9-]+)\"").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.True(links.Count > 20);
        Assert.All(links, id => Assert.Contains($"id=\"{id}\"", html, StringComparison.Ordinal));
        Assert.DoesNotContain("<b>Privacy</b> on the review toolbar", html, StringComparison.Ordinal);
        Assert.DoesNotContain("? →", html, StringComparison.Ordinal);
    }
}
