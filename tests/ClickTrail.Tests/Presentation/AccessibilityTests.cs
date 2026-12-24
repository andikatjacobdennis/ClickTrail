using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ClickTrail.Core.Model;
using ClickTrail.Core.Privacy;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Presentation.Controls;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.Studio;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Presentation.Views;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>
/// ClickTrail for people who have the screen read out, who work without a mouse, or who see little: the check that every picture of a
/// window goes through, the windows that no other test draws, what is told to a screen reader, and what is drawn with the keyboard.
/// </summary>
public sealed class AccessibilityTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeRecordingService _rec = new();
    private readonly FakeEditUi _ui = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly FakeMessages _messages = new();

    public void Dispose() => _dir.Dispose();

    private RecorderViewModel Recorder() => new(_rec, _settings, new FakeExporter(), new FileRecordingStore(_dir.Path), new FakeCapture(), new FakeCommentUi(), _messages, new FakeFiles(),
        new FakeDialogs(), new NullShell(), new FakeClock(), new FakeOverlay(), new FakeEditor(), _ui, new ClickTrail.Core.Editing.ReviewEditor(), uiState: new UiState(Path.Combine(_dir.Path, "ui.json")));

    private static void Styles()
    {
        if (Application.Current!.Resources.MergedDictionaries.Count == 0)
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(ThemeService.ControlsUri) });
    }

    /// <summary>What waits until the program has a moment is done.</summary>
    private static void Rest() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    // ------------------------------------------------------------------ the check itself

    private sealed record Made(string Name, int Number);

    private static List<string> ProblemsOf(params UIElement[] things)
    {
        var panel = new StackPanel();
        foreach (var t in things) panel.Children.Add(t);
        var host = new Border { Width = 400, Height = 300, Background = Brushes.White, Child = panel };
        host.Measure(new Size(400, 300));
        host.Arrange(new Rect(0, 0, 400, 300));
        host.UpdateLayout();
        return AccessAudit.Problems(host).ToList();
    }

    [Fact]
    public void The_check_finds_what_is_hard_to_use_and_leaves_the_rest_alone() => StaTest.Run(() =>
    {
        static Button Button(object? content, double wide = 80, double high = 24) => new() { Content = content, Width = wide, Height = high, FontSize = high < 24 ? 7 : 12 };
        static ControlTemplate Plain() => new(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        static void Finds(string words, params UIElement[] things) => Assert.Contains(ProblemsOf(things), p => p.Contains(words, StringComparison.Ordinal));
        static void Fine(params UIElement[] things) => Assert.Empty(ProblemsOf(things));
        static TextBlock Text(string colour, double size = 12) => new() { Text = "Some words", FontSize = size, Foreground = (Brush)new BrushConverter().ConvertFromInvariantString(colour)! };
        static System.Windows.Shapes.Path Sign(string colour) => new() { Data = Geometry.Parse("M0,0 L12,12"), Stroke = (Brush)new BrushConverter().ConvertFromInvariantString(colour)!, StrokeThickness = 2 };

        // Names.
        Fine(Button("Save"));
        Finds("a Button of the window has no name", Button(null));
        Finds("has no name", new TextBox());
        var named = new TextBox();
        AutomationProperties.SetName(named, "Your name");
        Fine(named);
        var rows = new ListBox { ItemsSource = new[] { new Made("one", 1) } };
        AutomationProperties.SetName(rows, "Things");
        Finds("a ListBoxItem is read out as \"Made { Name = one, Number = 1 }\"", rows);
        var spoken = new ListBox { ItemsSource = new[] { "One thing { \"pace\": 0.8 }" } };
        AutomationProperties.SetName(spoken, "Things");
        Fine(spoken);
        // The keyboard.
        Finds("the keyboard cannot reach \"Save\"", new Button { Content = "Save", Width = 80, Height = 24, Focusable = false });
        Fine(new Button { Content = "Save", Width = 80, Height = 24, IsEnabled = false, Focusable = false });
        Finds("one does not see when the keyboard is at \"Save\"", new Button { Content = "Save", Width = 80, Height = 24, FocusVisualStyle = null, Template = Plain() });
        Finds("the keyboard cannot move the page", new ScrollViewer { Height = 50, Focusable = false, Content = new TextBlock { Text = "Long", Height = 200 } });
        Fine(new ScrollViewer { Height = 50, Content = new TextBlock { Text = "Long", Height = 200 } });
        // A bar that lies on the page, as in the new look, covers what is below it.
        var under = LongPage("Words that go on to the edge of the page and further, line after line, until the page is full of them.");
        Finds("lies under the bar that moves the page", under);
        Finds("\"Save\" lies under the bar", LongPage(new Button { Content = "Save", Height = 200 }));
        Fine(LongPage(new TextBlock { Text = "Short", Height = 200 }));
        Fine(LongPage(new Button { Content = "Save", Height = 200, Margin = new Thickness(0, 0, 14, 0) }));
        // Size, unless there is room.
        Finds("\"A\" is only 20 by 16 and close to \"B\"", Button("A", 20, 16), Button("B", 20, 16));
        var apart = Button("B", 20, 16);
        apart.Margin = new Thickness(0, 9, 0, 0);
        Fine(Button("A", 20, 16), apart);
        // Letters.
        Finds("Alt+S belongs to more than one thing: \"Save\", \"Send\"", Button("_Save"), Button("_Send"));
        Fine(Button("_Save"), Button("S_end"));
        // Colours.
        Finds("\"Some words\" stands out only 2.85 : 1", Text("#999999"));
        Fine(Text("#767676"));
        Finds("stands out only", Text("#888888"));
        Fine(Text("#888888", 24));                                      // large text may be lighter
        Fine(new Border { Background = Brushes.Black, Child = Text("#999999") });
        Finds("the sign of \"More\" stands out only", Named(Button(Sign("#BBBBBB")), "More"));
        Fine(Named(Button(Sign("#666666")), "More"));
        // Pictures.
        var picture = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
        Finds("has no words for those who do not see it", new Image { Source = picture, Width = 60, Height = 60, Stretch = Stretch.Fill });
        Fine(Named(new Image { Source = picture, Width = 60, Height = 60, Stretch = Stretch.Fill }, "A cat"));
        Fine(Named(Button(new Image { Source = picture, Width = 60, Height = 60, Stretch = Stretch.Fill }, 80, 80), "A cat"));
        // What lies under something else, and what a page cuts off, is not met.
        Fine(new Underneath { IsCovered = true, Children = { Button(null) } });
        Finds("has no name", new Underneath { Children = { Button(null) } });
        static StackPanel Three() => new() { Children = { Button("A", 80, 24), Button("B", 20, 16), Button("C", 20, 16) } };
        Assert.DoesNotContain(ProblemsOf(new Border { Height = 24, ClipToBounds = true, Child = Three() }), p => p.Contains("close to", StringComparison.Ordinal));
        // What has no room, unless one can move it into sight.
        Finds("\"B\" is not seen at all", new Border { Height = 24, ClipToBounds = true, Child = Three() });
        Fine(new ScrollViewer { Height = 26, Content = Three() });
        static TextBlock Words(string text) => new() { Text = text };
        Finds("is cut off", new Border { Width = 40, HorizontalAlignment = HorizontalAlignment.Left, Child = Words("Words that need more room") });
        Finds("is cut off", new Border { Height = 9, Child = Words("Words") });
        Fine(new Border { Width = 40, HorizontalAlignment = HorizontalAlignment.Left, Child = new TextBlock { Text = "Words that need more room", TextWrapping = TextWrapping.Wrap } });
        Finds("\"Below\" is not seen at all", new Border { Height = 300 }, Words("Below"));
        Finds("is shortened: it needs", new TextBlock { Text = "Words that need more room", TextTrimming = TextTrimming.CharacterEllipsis, Width = 60 });
        Fine(new TextBlock { Text = "Words that need more room", TextTrimming = TextTrimming.CharacterEllipsis, Width = 60, ToolTip = "Words that need more room" });
        Fine(new TextBlock { Text = "Words", TextTrimming = TextTrimming.CharacterEllipsis, Width = 60 });

        static T Named<T>(T e, string name) where T : FrameworkElement { AutomationProperties.SetName(e, name); return e; }
    });

    [Fact]
    public void Contrast_is_measured_as_the_guidelines_say()
    {
        Assert.Equal(21, AccessAudit.Contrast(Colors.Black, Colors.White), 2);
        Assert.Equal(1, AccessAudit.Contrast(Colors.White, Colors.White), 2);
        Assert.Equal(4.54, AccessAudit.Contrast(Color.FromRgb(0x76, 0x76, 0x76), Colors.White), 2);
        Assert.Equal(5.74, AccessAudit.Contrast(Color.FromArgb(0x99, 0, 0, 0), Colors.White), 2);   // half-transparent ink is seen on what is below
    }

    // ------------------------------------------------------------------ the windows that no other test draws

    public static TheoryData<ThemeVariant, bool> Looks => new()
    {
        { ThemeVariant.Classic, false }, { ThemeVariant.ModernLight, false }, { ThemeVariant.ModernDark, false }, { ThemeVariant.Contrast, false }, { ThemeVariant.Contrast, true },
    };

    /// <summary>The largest size of text that people often choose, on a small screen: a window then has as much room as half of it.</summary>
    private static void Large(Action draw)
    {
        TextSize.Try(2, new Size(1366, 728));
        try { draw(); }
        finally { TextSize.Try(); }
    }

    [Fact]
    public void The_size_of_text_is_that_of_the_system_and_windows_stay_on_the_screen()
    {
        Assert.Equal(1, TextSize.Of(null));
        Assert.Equal(1, TextSize.Of("150"));
        Assert.Equal(1, TextSize.Of(40));
        Assert.Equal(1.5, TextSize.Of(150));
        Assert.Equal(2.25, TextSize.Of(900));
        StaTest.Run(() =>
        {
            var window = new Window { Width = 640, Height = 480, MinWidth = 360, MinHeight = 240 };
            TextSize.Fit(window, 1.5, new Size(1366, 728));
            Assert.Equal((960, 720, 540, 360), (window.Width, window.Height, window.MinWidth, window.MinHeight));
            TextSize.Fit(window, 2, new Size(1366, 728));
            Assert.Equal((1366, 728, 1080, 720), (window.Width, window.Height, window.MinWidth, window.MinHeight));
            Assert.Equal(double.PositiveInfinity, window.MaxHeight);
            window = new Window { Width = 500, SizeToContent = SizeToContent.Height };
            TextSize.Fit(window, 2, new Size(1366, 728));
            Assert.Equal((1000, 1366, 728), (window.Width, window.MaxWidth, window.MaxHeight));
            Assert.True(double.IsNaN(window.Height));
        });
        Large(() => Assert.InRange(TextSize.Room.Height, 330, 350));
        // The editor shows many things at once, so it grows only as far as they all have their room.
        TextSize.Try(2);
        Assert.Equal(1.2, StudioWindow.SizeOn(new Size(1366, 720)), 3);
        Assert.Equal(2, StudioWindow.SizeOn(new Size(2560, 1400)), 3);
        Assert.Equal(1, StudioWindow.SizeOn(new Size(800, 600)), 3);
        TextSize.Try();
    }

    [Theory]
    [InlineData(ThemeVariant.Classic)]
    [InlineData(ThemeVariant.ModernDark)]
    public void Everything_in_a_window_grows_with_the_text(ThemeVariant variant) => StaTest.Run(() =>
    {
        Styles();
        var window = StepEditUi.WindowOfDetails(new RecordingDetails("Save a document", "The office", "How to save a document."));
        var own = Content(window, null);
        var host = new Border { Child = own };
        host.SetResourceReference(Border.BackgroundProperty, "DialogBackgroundBrush");
        Dressed.Dress(host, variant);
        double usual = Height(520);
        foreach (double times in new[] { 1.25, 1.5, 2, 2.25 })
        {
            TextSize.Put(host.Resources, times);
            // (At its usual size a line of small letters is rounded to whole dots, so it is not exact.)
            Assert.InRange(Height(520 * times) / usual, times * 0.96, times * 1.04);
            var picture = new System.Windows.Media.Imaging.RenderTargetBitmap((int)host.ActualWidth, (int)host.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            picture.Render(host);
            ReviewRenderingTests.Keep(picture, $"grown-{times * 100:0}-{variant}.png");
        }

        double Height(double width)
        {
            host.Measure(new Size(width, double.PositiveInfinity));
            host.Arrange(new Rect(0, 0, width, host.DesiredSize.Height));
            host.UpdateLayout();
            return host.DesiredSize.Height;
        }
    });

    [Fact]
    public void What_has_no_room_beside_something_stands_below_it() => StaTest.Run(() =>
    {
        Border words = new() { Width = 200, Height = 20 }, buttons = new() { Width = 120, Height = 30, HorizontalAlignment = HorizontalAlignment.Left };
        var both = new BesideOrBelow { Children = { words, buttons } };
        Assert.Equal((false, 320, 30), Laid(both, 320));
        Assert.Equal((280, 0), Place(buttons, 400, both));
        Assert.Equal((true, 200, 50), Laid(both, 319));
        Assert.Equal((0, 20), Place(buttons, 300, both));
        // Words that wrap may give way, down to a width that is said.
        words.Width = double.NaN;
        words.Child = new TextBlock { Text = "Words that are longer than there is room for in one line", TextWrapping = TextWrapping.Wrap };
        both.Least = 100;
        Assert.False(Laid(both, 220).Below);
        Assert.True(Laid(both, 219).Below);
        // What is not shown needs no room.
        (both.Least, buttons.Visibility) = (double.NaN, Visibility.Collapsed);
        Assert.False(Laid(both, 60).Below);
        both.Children.Remove(buttons);
        Assert.False(Laid(both, 60).Below);

        static (bool Below, double Width, double Height) Laid(BesideOrBelow panel, double room)
        {
            panel.Measure(new Size(room, double.PositiveInfinity));
            return (panel.IsBelow, panel.DesiredSize.Width, panel.DesiredSize.Height);
        }
        static (double X, double Y) Place(UIElement part, double room, BesideOrBelow panel)
        {
            panel.Measure(new Size(room, 100));
            panel.Arrange(new Rect(0, 0, room, panel.DesiredSize.Height));
            var at = part.TranslatePoint(new Point(), panel);
            return (at.X, at.Y - (panel.IsBelow ? 0 : (panel.DesiredSize.Height - part.RenderSize.Height) / 2));
        }
    });

    /// <summary>A page that is higher than its place, with a bar that lies on it.</summary>
    private static ScrollViewer LongPage(object content)
    {
        const string look = """
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ScrollViewer">
              <Grid>
                <ScrollContentPresenter x:Name="PART_ScrollContentPresenter" />
                <ScrollBar x:Name="PART_VerticalScrollBar" HorizontalAlignment="Right" Width="14" Maximum="{TemplateBinding ScrollableHeight}" Visibility="{TemplateBinding ComputedVerticalScrollBarVisibility}" />
              </Grid>
            </ControlTemplate>
            """;
        return new ScrollViewer
        {
            Width = 200, Height = 60, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(look),
            Content = content is string words ? new TextBlock { Text = words, TextWrapping = TextWrapping.Wrap, LineHeight = 30 } : content,
        };
    }

    [Fact]
    public void The_words_of_a_page_end_before_the_bar_that_moves_it() => StaTest.Run(() =>
    {
        Styles();
        const string text = "Words that go on to the edge of the page and further, line after line, until the page is full of them.";
        var page = Clear(LongPage(text));
        var words = (TextBlock)page.Content;
        words.Margin = new Thickness(4, 0, 2, 0);
        var window = new Border { Child = page };
        Assert.Equal(14, After(60));
        Assert.Equal(2, After(300));
        Assert.Equal(14, After(60));
        Assert.Empty(ProblemsOf(Clear(LongPage(text))));
        // One that has more room of its own keeps it.
        var wide = Clear(LongPage(new Border { Height = 200, Margin = new Thickness(0, 0, 30, 0) }));
        Assert.Empty(ProblemsOf(wide));
        Assert.Equal(30, ((Border)wide.Content).Margin.Right);

        static ScrollViewer Clear(ScrollViewer page)
        {
            ClickTrail.Presentation.Controls.LongPage.SetKeepsClear(page, true);
            return page;
        }

        double After(double height)
        {
            page.Height = height;
            window.Measure(new Size(400, 400));
            window.Arrange(new Rect(0, 0, 400, 400));
            window.UpdateLayout();
            Assert.Equal((height, 4), (page.ActualHeight, words.Margin.Left));
            return words.Margin.Right;
        }
    });

    [Fact]
    public void A_page_is_a_stop_of_the_tab_key_only_while_it_is_longer_than_its_place() => StaTest.Run(() =>
    {
        Styles();
        var words = new Border { Height = 100 };
        var page = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = words };
        ClickTrail.Presentation.Controls.LongPage.SetName(page, "Saving");
        Assert.Equal("Saving", AutomationProperties.GetName(page));
        Assert.False(After(100));
        Assert.True(After(500));
        Assert.False(After(80));

        bool After(double height)
        {
            words.Height = height;
            page.Measure(new Size(200, 120));
            page.Arrange(new Rect(0, 0, 200, 120));
            page.UpdateLayout();
            return page.Focusable;
        }
    });

    [Theory]
    [InlineData(ThemeVariant.Classic)]
    [InlineData(ThemeVariant.ModernLight)]
    [InlineData(ThemeVariant.Contrast)]
    public void With_large_text_on_a_small_screen_nothing_is_out_of_reach(ThemeVariant variant) => StaTest.Run(() => Large(() =>
    {
        Styles();
        Draw(variant, false, "large-about", 480, 0, new AboutView { DataContext = new AboutViewModel(new NullShell(), new NoClipboard(), _messages) });
        Draw(variant, false, "large-comment", 0, 0, new CommentDialogWindow { Width = 720 });
        var palette = new CommandPaletteWindow(Recorder().PaletteEntries());
        palette.Refresh();
        Draw(variant, false, "large-palette", 0, 0, palette);
        Draw(variant, false, "large-tour", 0, 0, new TourWindow());
        Draw(variant, false, "large-whats-new", 0, 0, new TourWindow(new Tour.Page(ClickTrail.Core.Text.AppWords.T($"What's new in ClickTrail {WhatsNew.Version}"), string.Join("\n", WhatsNew.Items.Select(i => "• " + i)))));
        Draw(variant, false, "large-report", 0, 0, new ReportWindow("Guide statistics", string.Join("\n", Enumerable.Range(1, 60).Select(n => $"Step {n}: 3 seconds"))));
        Draw(variant, false, "large-form-step", 0, 0, StepEditUi.WindowOfStep(3, "Type the name", "Any name will do.", new KeptText(KeptTextKind.Code, "for (int i = 0; i < 3; i++)\n{\n    Count(i);\n}", "csharp")));
        Draw(variant, false, "large-form-details", 0, 0, StepEditUi.WindowOfDetails(new RecordingDetails("Save a document", "The office", "How to save a document.")));
        Draw(variant, false, "large-form-keep", 0, 0, StepEditUi.WindowOfKeeping(new StepsToKeep("Signing in", "1-3"), 8));
        PrivacyFinding[] found = { new(1, SensitiveKind.Email, FindingPlace.Screenshot, new PixelRect(10, 10, 80, 20), "m…@example.com", "maria@example.com"), new(2, SensitiveKind.Phone, FindingPlace.Description, null, "+49 …", "+49 30 1234567") };
        Draw(variant, false, "large-privacy", 0, 0, PrivacyUi.Form(found, true, PrivacyHiding.Unseen(new[] { 2 }, false)).Window, settle: Rest);
        for (int page = 0; page < SettingsViewModel.PageNames.Length; page++)
        {
            var vm = new SettingsViewModel(new InMemorySettingsService(), new FakeFiles(), _messages) { SelectedPage = page, Scope = RecordScope.Region };
            Draw(variant, false, "large-settings-" + page, 660, 0, new SettingsView { DataContext = vm });
        }
        Draw(variant, false, "large-shortcuts", 860, 0, new ShortcutsView { DataContext = new ShortcutsViewModel(_settings) }, Rest);
        var idle = Recorder();
        Draw(variant, false, "large-bar", (int)TextSize.Room.Width, 0, Content(new MainWindow(idle), idle));
        var step = new StepViewModel(new RecordedStep { Number = 1, Description = "Click “Save”", ScreenshotStatus = ScreenshotStatus.Disabled }, () => null);
        var viewer = new ScreenshotViewerViewModel(new[] { step }, step, (_, _) => Task.FromResult(true), false, (_, _) => Task.FromResult(true), EditTool.Box);
        Draw(variant, false, "large-picture", 0, 0, new ScreenshotViewerWindow(viewer), viewer);
    }));

    /// <summary>What a window shows, taken out of it.</summary>
    private static FrameworkElement Content(Window window, object? data)
    {
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        foreach (var key in window.Resources.Keys) content.Resources[key] = window.Resources[key];
        if (data is not null) content.DataContext = data;
        content.SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "UiFontFamily");
        content.SetResourceReference(System.Windows.Documents.TextElement.FontSizeProperty, "UiFontSize");
        return content;
    }

    private static void Draw(ThemeVariant variant, bool light, string name, int width, int height, Window window, object? data = null, Action? settle = null)
    {
        if (TextSize.Factor > 1)
        {
            // As large as it is on that screen; its content is drawn at its usual size, in what is left of the room.
            (width, height) = (Inside(window.Width, window.MinWidth, TextSize.Screen.Width, 0), window.SizeToContent == SizeToContent.Manual ? Inside(window.Height, window.MinHeight, TextSize.Screen.Height, Title) : -(int)TextSize.Room.Height);
            Assert.True(width > 0, name + " has no width of its own.");
            static int Inside(double measure, double least, double most, double title) => (int)((Math.Max(measure, least) <= most + 0.01 ? Math.Max(measure, least) - 16 - title : double.NaN) / TextSize.Factor);
        }
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        var own = new Border { Child = content };
        foreach (var key in window.Resources.Keys) own.Resources[key] = window.Resources[key];
        if ((data ?? window.DataContext) is { } context) own.DataContext = context;
        // The colours and the type that the window itself gives its content, in this look.
        Dressed.Dress(window, variant, light);
        own.Background = window.Background;
        System.Windows.Documents.TextElement.SetForeground(own, window.Foreground);
        System.Windows.Documents.TextElement.SetFontFamily(own, window.FontFamily);
        System.Windows.Documents.TextElement.SetFontSize(own, window.FontSize);
        // (What lies over the whole screen keeps the measures of the screen; only its words grow.)
        if (window is not CommentOverlayWindow) Follows(own, content, name);
        ReviewRenderingTests.Snapshot(variant, name + (light ? "-light" : ""), width, height, own, settle, light, little: window is not (CommentOverlayWindow or CommandPaletteWindow));
    }

    /// <summary>A page that a window of the program is made for: the window is as large as the page.</summary>
    private static void Draw(ThemeVariant variant, bool light, string name, int width, int height, FrameworkElement content, Action? settle = null)
    {
        if (TextSize.Factor > 1) (width, height) = (Math.Min(width, (int)TextSize.Room.Width), -(int)TextSize.Room.Height);
        ReviewRenderingTests.Snapshot(variant, name + (light ? "-light" : ""), width, height, content, settle, light);
    }

    private static double Title => SystemParameters.WindowCaptionHeight;

    /// <summary>Everything in the window grows with the size of text that is chosen in the settings of the system.</summary>
    private static void Follows(FrameworkElement around, FrameworkElement content, string name)
    {
        TextSize.Put(around.Resources, 1.5);
        Assert.True(content.LayoutTransform.Value is { M11: 1.5, M22: 1.5 }, name + " does not follow the size of text.");
        Assert.Equal(TextFormattingMode.Ideal, TextOptions.GetTextFormattingMode(content));
        around.Resources.Remove(TextSize.ScaleKey);
        around.Resources.Remove(TextSize.ModeKey);
    }

    private sealed class NoClipboard : IClipboardService
    {
        public bool SetGuide(string html, string text) => true;
        public bool SetStep(BitmapSource? image, string html, string text) => true;
    }

    [Theory, MemberData(nameof(Looks))]
    public void Small_windows_can_be_used_by_everybody(ThemeVariant variant, bool light) => StaTest.Run(() =>
    {
        Styles();
        Draw(variant, light, "about", 480, 520, new AboutView { DataContext = new AboutViewModel(new NullShell(), new NoClipboard(), _messages) });
        Draw(variant, light, "comment", 370, 290, new CommentDialogWindow());
        var palette = new CommandPaletteWindow(Recorder().PaletteEntries());
        palette.Refresh();
        Draw(variant, light, "palette", 520, 420, palette);
        Draw(variant, light, "tour", 520, 300, new TourWindow());
        var second = new TourWindow();
        second.Show(1);
        Draw(variant, light, "tour-2", 520, 300, second);
        Draw(variant, light, "whats-new", 520, 420, new TourWindow(new Tour.Page(ClickTrail.Core.Text.AppWords.T($"What's new in ClickTrail {WhatsNew.Version}"), string.Join("\n", WhatsNew.Items.Select(i => "• " + i)))));
        Draw(variant, light, "report", 640, 480, new ReportWindow("Guide statistics", string.Join("\n", Enumerable.Range(1, 60).Select(n => $"Step {n}: 3 seconds"))));
        Draw(variant, light, "form-step", 520, 0, StepEditUi.WindowOfStep(3, "Type the name", "Any name will do.", new KeptText(KeptTextKind.Code, "for (int i = 0; i < 3; i++)\n{\n    Count(i);\n}", "csharp")));
        Draw(variant, light, "form-details", 520, 0, StepEditUi.WindowOfDetails(new RecordingDetails("Save a document", "The office", "How to save a document.")));
        Draw(variant, light, "form-keep", 520, 0, StepEditUi.WindowOfKeeping(new StepsToKeep("Signing in", "1-3"), 8));
        Draw(variant, light, "countdown", 260, 220, CountdownUi.Face(3).Face);
        var screen = new PixelRect(0, 0, 1280, 720);
        Draw(variant, light, "area", 1280, 720, new CommentOverlayWindow(new MonitorInfo(screen, screen, 96, true), RegionPicker.Hint(2)));

        PrivacyFinding[] found =
        {
            new(1, SensitiveKind.Email, FindingPlace.Screenshot, new PixelRect(10, 10, 80, 20), "m…@example.com", "maria@example.com"),
            new(2, SensitiveKind.Phone, FindingPlace.Description, null, "+49 …", "+49 30 1234567"),
            new(0, SensitiveKind.AccountName, FindingPlace.Title, null, "m…a", "maria"),
        };
        foreach (bool saving in new[] { true, false }) Draw(variant, light, saving ? "privacy-saving" : "privacy", 680, 420, PrivacyUi.Form(found, saving, saving ? PrivacyHiding.Unseen(new[] { 2, 3 }, true) : null).Window, settle: Rest);
    });

    [Theory, MemberData(nameof(Looks))]
    public void Every_page_of_the_settings_can_be_used_by_everybody(ThemeVariant variant, bool light) => StaTest.Run(() =>
    {
        Styles();
        for (int page = 0; page < SettingsViewModel.PageNames.Length; page++)
        {
            var vm = new SettingsViewModel(new InMemorySettingsService(), new FakeFiles(), _messages) { SelectedPage = page, Scope = RecordScope.Region };
            Draw(variant, light, "settings-all-" + page, 660, 660, new SettingsView { DataContext = vm });
        }
        var chosen = new SettingsViewModel(new InMemorySettingsService(), new FakeFiles(), _messages) { FindText = "dark" };
        Draw(variant, light, "settings-found", 660, 660, new SettingsView { DataContext = chosen });
        using var keys = new ShortcutsViewModel(_settings).Keys;
        Draw(variant, light, "keys", 880, 780, new KeysView { DataContext = keys }, Rest);
    });

    [Theory, MemberData(nameof(Looks))]
    public async Task The_main_window_can_be_used_by_everybody(ThemeVariant variant, bool light)
    {
        StaTest.Run(() =>
        {
            Styles();
            var idle = Recorder();
            Draw(variant, light, "bar", 900, 60, new MainWindow(idle), idle);
        });
        var vm = Recorder();
        await vm.StartAsync();
        await vm.StopAsync();
        var shot = Path.Combine(_dir.Path, "shot.png");
        using (var frame = ClickTrail.Core.Imaging.CapturedFrame.Allocate(new PixelRect(0, 0, 900, 420)))
        {
            for (int i = 0; i < frame.Pixels.Length; i += 4) { frame.Pixels[i] = 235; frame.Pixels[i + 1] = 225; frame.Pixels[i + 2] = 215; frame.Pixels[i + 3] = 255; }
            using var to = File.Create(shot);
            new WicPngEncoder().EncodePng(frame, to);
        }
        var s = _rec.Session!;
        s.Steps[0].Description = "Click “Save”";
        s.Steps.Add(new RecordedStep { Number = 2, Description = "Press Ctrl+S in Example Editor", Action = ActionKind.KeyPress, KeyChord = "Ctrl+S", ScreenshotStatus = ScreenshotStatus.Disabled, Comment = "Saves the file" });
        s.Steps.Add(new RecordedStep { Number = 3, Description = "Double-click “Report.docx” in Example Files", ScreenshotStatus = ScreenshotStatus.Expired, ExcludeFromExport = true });
        (vm.SearchText, vm.SearchText) = (" ", "");
        vm.ShowThumbnails = true;
        Assert.True(vm.IsReviewMode);
        StaTest.Run(() =>
        {
            Styles();
            Draw(variant, light, "main-review", 1100, 860, new MainWindow(vm), vm, Rest);
            // A picture on its own, looked at and drawn on.
            var step = new StepViewModel(new RecordedStep { Number = 1, Description = "Click “Save”", ScreenshotFile = "x", ScreenshotStatus = ScreenshotStatus.Captured }, () => shot);
            foreach (bool draws in new[] { false, true })
            {
                var viewer = new ScreenshotViewerViewModel(new[] { step }, step, (_, _) => Task.FromResult(true), false, (_, _) => Task.FromResult(true), draws ? EditTool.Box : null);
                Draw(variant, light, draws ? "picture-drawing" : "picture", 1000, 600, new ScreenshotViewerWindow(viewer), viewer);
            }
        });
    }

    [Theory]
    [InlineData(ThemeVariant.Contrast, true)]
    public void The_editor_can_be_used_in_a_light_contrast_theme(ThemeVariant variant, bool light) => StudioDesk.Run(async d =>
    {
        using var w = StudioViewTests.Show(d, variant, light: light);
        await d.OpenAsync(StudioViewTests.Rich);
        await StudioViewTests.DrawnAsync(d);
        w.Snapshot("scenes-light", variant);
        d.Vm.Tab = StudioTab.Words;
        w.Snapshot("words-light", variant);
    });

    // ------------------------------------------------------------------ menus

    [Fact]
    public async Task No_letter_stands_twice_in_a_menu()
    {
        var recording = Recorder();
        await recording.StartAsync();
        StaTest.Run(() =>
        {
            Styles();
            Unique("the tray", new MainWindow(recording).TrayMenu());
        });
        var vm = new RecorderViewModel(new FakeRecordingService(), _settings, new FakeExporter(), new FileRecordingStore(_dir.Path), new FakeCapture(), new FakeCommentUi(), _messages, new FakeFiles(), new FakeDialogs(), new NullShell(), new FakeClock(), new FakeOverlay(), new FakeEditor());
        await vm.StartAsync();
        await vm.StopAsync();
        StaTest.Run(() =>
        {
            Styles();
            var window = new MainWindow(vm);
            Unique("Tools", window.ToolsMenu(null));
            Unique("Help", window.HelpMenu);
            Unique("More", ReviewView.MoreMenu(vm, vm.ReviewSteps[0]));
        });
        StudioDesk.Run(d =>
        {
            using var w = StudioViewTests.Show(d);
            Unique("the editor", w.Named<Menu>("Menus"));
            return Task.CompletedTask;
        });

        static void Unique(string where, ItemsControl menu)
        {
            var letters = menu.Items.OfType<MenuItem>().Select(m => (string)m.Header).Where(h => h.Replace("__", "", StringComparison.Ordinal).Contains('_', StringComparison.Ordinal))
                .GroupBy(h => char.ToUpperInvariant(h[h.IndexOf('_', StringComparison.Ordinal) + 1])).ToList();
            Assert.True(letters.Count > 2, where + " has no letters.");
            Assert.All(letters, g => Assert.True(g.Count() == 1, $"{where}: {g.Key} stands for {string.Join(" and ", g)}"));
            Assert.Empty(AltLetters.Wrong(menu.Items.OfType<MenuItem>().Select(m => (string)m.Header)));
        }
    }

    // ------------------------------------------------------------------ what is told

    [Fact]
    public void A_live_text_is_told_when_it_changes_and_is_seen() => StaTest.Run(() =>
    {
        var told = new List<string>();
        var (live, quiet, hidden) = (new TextBlock(), new TextBlock(), new TextBlock { Visibility = Visibility.Collapsed });
        AutomationProperties.SetLiveSetting(live, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(hidden, AutomationLiveSetting.Polite);
        void Hear(TextBlock t) { if (t == live || t == quiet || t == hidden) told.Add(t.Text); }
        LiveTexts.Told += Hear;
        try
        {
            (live.Text, quiet.Text, hidden.Text) = ("The check has ended.", "Not marked.", "Not seen.");
            Rest();
            Assert.Equal(new[] { "The check has ended." }, told);
            live.Text = "";
            Rest();
            Assert.Single(told);
            // It becomes visible with its text, as most messages do.
            hidden.Text = "Saved.";
            hidden.Visibility = Visibility.Visible;
            Rest();
            Assert.Equal(new[] { "The check has ended.", "Saved." }, told);
            AutomationProperties.SetLiveSetting(live, AutomationLiveSetting.Off);
            live.Text = "Nobody asked.";
            Rest();
            Assert.Equal(2, told.Count);
        }
        finally { LiveTexts.Told -= Hear; }
    });

    [Fact]
    public void The_chosen_command_and_the_pages_of_the_tour_are_read_out() => StaTest.Run(() =>
    {
        Styles();
        var told = new List<string>();
        ReadOut.Told += told.Add;
        try
        {
            var palette = new CommandPaletteWindow(new[]
            {
                new PaletteEntry("Guide", "Save as...", "Ctrl+S", new Prism.Commands.DelegateCommand(() => { })), new PaletteEntry("Guide", "Copy", "", new Prism.Commands.DelegateCommand(() => { })),
            });
            palette.Refresh();
            Assert.Contains("Save as..., Ctrl+S, 1 of 2", told[^1], StringComparison.Ordinal);
            palette.Choose(1);
            Assert.EndsWith("Copy, 2 of 2", told[^1], StringComparison.Ordinal);
            palette.Choose(5);
            Assert.EndsWith("Copy, 2 of 2", told[^1], StringComparison.Ordinal);
            palette.Query = "zzz";
            Assert.Equal("No command has these letters.", told[^1]);
        }
        finally { ReadOut.Told -= told.Add; }
    });

    [Fact]
    public void What_lies_under_the_drawing_board_is_not_read_out() => StaTest.Run(() =>
    {
        var under = new Underneath { Children = { new Button { Content = "Save" } } };
        under.Measure(new Size(200, 100));
        under.Arrange(new Rect(0, 0, 200, 100));
        var peer = UIElementAutomationPeer.CreatePeerForElement(under)!;
        Assert.Single(peer.GetChildren()!);
        under.IsCovered = true;
        Assert.Empty(peer.GetChildren() ?? new List<AutomationPeer>());
        under.IsCovered = false;
        Assert.Single(peer.GetChildren()!);
    });

    [Fact]
    public void Rows_say_what_is_in_them()
    {
        Assert.Equal("Step 3: Click “Save”", new StepViewModel(new RecordedStep { Number = 3, Description = "Click “Save”" }, () => null).ToString());
        Assert.Equal("Move scene, 10:14, the video as it is now", new HistoryRow(1, "Move scene", "10:14", true, false).ToString());
        Assert.Equal("Move scene, 10:14, undone", new HistoryRow(1, "Move scene", "10:14", false, true).ToString());
        Assert.Equal("Version 4, yesterday", new VersionRow(4, "yesterday", "x").ToString());
        Assert.Equal("Signing in, 2 steps, 1 picture", new ClickTrail.Export.KeptSteps("Signing in", "x", 1, default, new[] { "a", "b" }).ToString());
        Assert.Equal("Step 2, telephone number, step text, +49 …",
            new PrivacyUi.Row { Finding = new PrivacyFinding(2, SensitiveKind.Phone, FindingPlace.Description, null, "+49 …", "+49 30") }.ToString().Replace("phone number", "telephone number", StringComparison.Ordinal).Replace("teletelephone", "telephone", StringComparison.Ordinal));
        Assert.Equal("Report, The guide that is open now", new GuideToSave("Report", null).ToString());
    }

    // ------------------------------------------------------------------ drawing with the keyboard

    [Fact]
    public void An_area_is_drawn_with_the_arrow_keys() => StaTest.Run(() =>
    {
        var surface = new DragSurface { Width = 400, Height = 200, Focusable = true };
        surface.Measure(new Size(400, 200));
        surface.Arrange(new Rect(0, 0, 400, 200));
        var told = new List<string>();
        surface.Began += p => told.Add($"from {p}");
        surface.Moved += p => told.Add($"to {p}");
        surface.Ended += p => told.Add($"ends {p}");
        surface.GivenUp += () => told.Add("given up");
        Assert.True(surface.Press(Key.Left, ModifierKeys.None));                             // it begins in the middle
        Assert.Equal(new Point(190, 100), surface.At);
        Assert.True(surface.Press(Key.Up, ModifierKeys.Shift));
        Assert.True(surface.Press(Key.Left, ModifierKeys.Control));
        Assert.Equal(new Point(90, 99), surface.At);
        Assert.Empty(told);
        Assert.True(surface.Press(Key.Enter, ModifierKeys.None));
        Assert.True(surface.IsDragging);
        surface.Press(Key.End, ModifierKeys.None);
        surface.Press(Key.PageDown, ModifierKeys.None);
        Assert.True(surface.Press(Key.Space, ModifierKeys.None));
        Assert.Equal(new[] { "from 90,99", "to 400,99", "to 400,200", "ends 400,200" }, told.Select(t => t.Replace(';', ',')));
        Assert.False(surface.IsDragging);
        // Esc gives the drag up; the next one is the window's.
        told.Clear();
        surface.Press(Key.Enter, ModifierKeys.None);
        Assert.True(surface.Press(Key.Escape, ModifierKeys.None));
        Assert.Equal("given up", told[^1]);
        Assert.False(surface.Press(Key.Escape, ModifierKeys.None));
        Assert.False(surface.Press(Key.Enter, ModifierKeys.Control));
        Assert.False(surface.Press(Key.A, ModifierKeys.None));
        // It never leaves the surface.
        for (int i = 0; i < 9; i++) surface.Press(Key.Right, ModifierKeys.Control);
        Assert.Equal(400, surface.At!.Value.X);
        // What has one place is made with one key.
        told.Clear();
        surface.IsOnePlace = true;
        surface.Press(Key.Enter, ModifierKeys.None);
        Assert.Equal(new[] { "from 400,200", "ends 400,200" }, told.Select(t => t.Replace(';', ',')));
        Assert.False(surface.IsDragging);
        Assert.Equal(AutomationControlType.Custom, UIElementAutomationPeer.CreatePeerForElement(surface)!.GetAutomationControlType());
    });

    [Fact]
    public void A_screenshot_is_marked_and_hidden_with_the_keyboard()
    {
        var path = Path.Combine(_dir.Path, "shot.png");
        using (var frame = ClickTrail.Core.Imaging.CapturedFrame.Allocate(new PixelRect(0, 0, 400, 200)))
        {
            using var to = File.Create(path);
            new WicPngEncoder().EncodePng(frame, to);
        }
        StaTest.Run(() =>
        {
            Styles();
            var step = new StepViewModel(new RecordedStep { Number = 1, Description = "d", ScreenshotFile = "x", ScreenshotStatus = ScreenshotStatus.Captured }, () => path);
            var vm = new ScreenshotViewerViewModel(new[] { step }, step, (_, _) => Task.FromResult(true), true, (_, _) => Task.FromResult(true));
            var window = new ScreenshotViewerWindow(vm);
            var content = (FrameworkElement)window.Content;
            window.Content = null;
            content.DataContext = vm;
            foreach (var key in window.Resources.Keys) content.Resources[key] = window.Resources[key];
            content.Measure(new Size(1000, 700));
            content.Arrange(new Rect(0, 0, 1000, 700));
            content.UpdateLayout();
            var paper = window.RedactionCanvas;
            Assert.InRange(paper.RenderSize.Width, 399.9, 400.1);                            // the picture in its own size
            Assert.True(paper.Focusable);
            paper.Press(Key.Home, ModifierKeys.None);
            paper.Press(Key.PageUp, ModifierKeys.None);
            paper.Press(Key.Right, ModifierKeys.None);
            paper.Press(Key.Enter, ModifierKeys.None);
            paper.Press(Key.Right, ModifierKeys.Control);
            paper.Press(Key.Down, ModifierKeys.None);
            paper.Press(Key.Down, ModifierKeys.None);
            Assert.Empty(vm.PendingRedactions);
            paper.Press(Key.Enter, ModifierKeys.None);
            // What is hidden is never smaller than what was drawn, so it can be a pixel more.
            var box = Assert.Single(vm.PendingRedactions);
            Assert.True(box is { X: 9 or 10, Y: 0, Width: 100 or 101, Height: 20 or 21 }, box.ToString());
            vm.Tool = EditTool.Number;
            paper.Press(Key.Enter, ModifierKeys.None);
            Assert.InRange(vm.PendingMarks[^1].From.X, 109, 111);
            Assert.InRange(vm.PendingMarks[^1].From.Y, 19, 21);
            vm.Tool = EditTool.Arrow;
            paper.Press(Key.Enter, ModifierKeys.None);
            paper.Press(Key.Escape, ModifierKeys.None);
            Assert.Equal(2, vm.PendingMarks.Count);
            vm.IsEditing = false;
            content.UpdateLayout();
            Assert.False(paper.Focusable);
        });
    }

    [Fact]
    public void An_area_of_the_screen_is_chosen_with_the_keyboard() => StaTest.Run(() =>
    {
        Styles();
        // A screen to the left of the main one.
        var place = new PixelRect(-1280, 40, 1280, 720);
        var overlay = new CommentOverlayWindow(new MonitorInfo(place, place, 96, false));
        var surface = (DragSurface)overlay.Content;
        overlay.Content = null;
        surface.Measure(new Size(1280, 720));
        surface.Arrange(new Rect(0, 0, 1280, 720));
        var (began, chosen) = (0, new List<PixelRect?>());
        overlay.SelectionStarted += (_, _) => began++;
        overlay.SelectionCompleted += (_, r) => chosen.Add(r);
        surface.Press(Key.Enter, ModifierKeys.None);
        surface.Press(Key.Right, ModifierKeys.Control);
        surface.Press(Key.Down, ModifierKeys.None);
        surface.Press(Key.Enter, ModifierKeys.None);
        Assert.Equal(1, began);
        Assert.Equal(new PixelRect(-1280 + 640, 40 + 360, 100, 10), Assert.Single(chosen));
        surface.Press(Key.Enter, ModifierKeys.None);
        surface.Press(Key.Enter, ModifierKeys.None);
        Assert.Null(chosen[^1]);                                                             // too small to be an area
        overlay.Close();
        Assert.Contains("Tab goes to the next screen", RegionPicker.Hint(2), StringComparison.Ordinal);
        Assert.DoesNotContain("Tab", RegionPicker.Hint(1), StringComparison.Ordinal);
    });

    [Fact]
    public void Private_things_are_ticked_with_the_space_bar_in_any_column() => StaTest.Run(() =>
    {
        Styles();
        var (window, read) = PrivacyUi.Form(new[] { new PrivacyFinding(1, SensitiveKind.Email, FindingPlace.Note, null, "m…", "m@example.com") }, false, null);
        var grid = ((DockPanel)window.Content).Children.OfType<DataGrid>().Single();
        Assert.Equal(KeyboardNavigationMode.Once, KeyboardNavigation.GetTabNavigation(grid));
        var row = (PrivacyUi.Row)grid.Items[0];
        Assert.True(row.Selected);
        Assert.Equal(PrivacyAction.Cancel, read().Action);
        // A window far outside the screen that never takes the keyboard from anybody.
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = window.Top = -20000;
        window.Show();
        try
        {
            window.UpdateLayout();
            var told = new List<string>();
            void Told(string text) => told.Add(text);
            ReadOut.Told += Told;
            foreach (var column in new[] { 0, 2, 4 })
            {
                grid.CurrentCell = new DataGridCellInfo(row, grid.Columns[column]);
                bool before = row.Selected;
                Press(Key.Space);
                Assert.Equal(!before, row.Selected);
            }
            ReadOut.Told -= Told;
            Assert.Equal(new[] { "Not ticked", "Ticked", "Not ticked" }, told);
            Press(Key.A);                                                                    // other keys are the list's own
            Assert.False(row.Selected);
        }
        finally { window.Close(); }

        void Press(Key key) => grid.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(grid)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
    });

    [Fact]
    public void The_narration_is_worked_with_the_arrow_keys() => StudioDesk.Run(async d =>
    {
        using var w = StudioViewTests.Show(d);
        await d.OpenAsync(StudioViewModelTests.Lesson);
        var vm = d.Vm;
        vm.Tab = StudioTab.Words;
        w.Lay();
        var list = w.Named<ListBox>("Transcript");
        bool Press(Key key, ModifierKeys held = ModifierKeys.None) => w.View.Press(key, held, list);
        var (first, second) = (vm.Transcript[0].Words, vm.Transcript[1].Words);
        Assert.Null(vm.SelectedWords);
        vm.JumpTo(0);
        // It begins at the word that is heard, or the next one.
        Assert.True(Press(Key.Right));
        Assert.Equal(new WordRange(1, 0, 1), vm.SelectedWords);
        Assert.StartsWith($"“{first[0].Text}” is selected.", vm.SelectedWordsText, StringComparison.Ordinal);
        Assert.True(Press(Key.Right));
        Assert.Equal(new WordRange(1, 1, 1), vm.SelectedWords);
        Assert.True(first[1].IsChosen && !first[0].IsChosen && first[1].IsSaid, "The video goes to the word.");
        // With Shift the selection grows, and shrinks when one goes back.
        Press(Key.Right, ModifierKeys.Shift);
        Press(Key.Right, ModifierKeys.Shift);
        Assert.Equal(new WordRange(1, 1, 3), vm.SelectedWords);
        Assert.Contains($"3 words are selected, from “{first[1].Text}” to “{first[3].Text}”", vm.SelectedWordsText, StringComparison.Ordinal);
        Press(Key.Left, ModifierKeys.Shift);
        Assert.Equal(new WordRange(1, 1, 2), vm.SelectedWords);
        Press(Key.Home, ModifierKeys.Shift);
        Assert.Equal(new WordRange(1, 0, 2), vm.SelectedWords);
        // On to the next scene, and back.
        Press(Key.End);
        Assert.Equal(new WordRange(1, first.Count - 1, 1), vm.SelectedWords);
        Press(Key.Right);
        Assert.Equal(new WordRange(2, 0, 1), vm.SelectedWords);
        Press(Key.Down, ModifierKeys.Shift);
        Assert.Equal(new WordRange(2, 0, second.Count), vm.SelectedWords);
        Press(Key.Up);
        Assert.Equal(1, vm.SelectedWords!.Scene);
        Press(Key.Up);
        Assert.Equal(1, vm.SelectedWords!.Scene);
        Press(Key.Left);
        Assert.Equal(new WordRange(1, 0, 1), vm.SelectedWords);
        // Delete takes the word out, Esc lets go.
        int words = first.Count;
        Assert.True(w.View.Press(Key.Delete, ModifierKeys.None, list));
        await d.SettleAsync();
        Assert.Equal(words - 1, vm.Transcript[0].Words.Count);
        Press(Key.Right);
        Assert.NotNull(vm.SelectedWords);
        Assert.True(w.View.Press(Key.Escape, ModifierKeys.None, list));
        Assert.Null(vm.SelectedWords);
        // Other keys stay what they are.
        Assert.False(vm.PressWord(Key.A, ModifierKeys.None));
        Assert.False(vm.PressWord(Key.Right, ModifierKeys.Control));
        // The list is a stop of the Tab key.
        Assert.True(list.Focusable && KeyboardNavigation.GetIsTabStop(list));
    });

    // ------------------------------------------------------------------ contrast themes

    [Fact]
    public void In_a_contrast_theme_only_its_own_colours_are_used() => StaTest.Run(() =>
    {
        if (!UriParser.IsKnownScheme("pack")) _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        foreach (bool light in new[] { false, true })
        {
            var host = new Border();
            Dressed.Dress(host, ThemeVariant.Contrast, light);
            var allowed = new[] { SystemColors.WindowColorKey, SystemColors.WindowTextColorKey, SystemColors.HotTrackColorKey, SystemColors.GrayTextColorKey, SystemColors.HighlightColorKey, SystemColors.HighlightTextColorKey, SystemColors.ControlColorKey, SystemColors.ControlTextColorKey }
                .Select(k => (Color)host.FindResource(k)).Append(Colors.Transparent).ToHashSet();
            var palette = host.Resources.MergedDictionaries.Single(m => m.Source?.OriginalString.EndsWith("/Contrast.xaml", StringComparison.Ordinal) == true);
            foreach (var key in palette.Keys.OfType<string>().Where(k => k.EndsWith("Brush", StringComparison.Ordinal) && !k.StartsWith("Overlay", StringComparison.Ordinal)))
            {
                // As something on the window has it.
                var on = new Border();
                host.Child = on;
                on.SetResourceReference(Border.BackgroundProperty, key);
                Assert.True(on.Background is SolidColorBrush b && allowed.Contains(b.Color), $"{key} is {(on.Background as SolidColorBrush)?.Color}");
            }
        }
    });

    [Fact]
    public void Other_colours_of_the_system_are_read_again() => StaTest.Run(() =>
    {
        if (!UriParser.IsKnownScheme("pack")) _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        var merged = new System.Collections.ObjectModel.Collection<ResourceDictionary>();
        var (metrics, palette) = ThemeService.DictionariesFor(ThemeVariant.Contrast);
        ThemeService.Replace(merged, "Metrics", metrics);
        ThemeService.Replace(merged, "Palette", palette);
        var before = merged[1];
        ThemeService.Replace(merged, "Palette", palette);
        Assert.Same(before, merged[1]);
        ThemeService.Replace(merged, "Palette", palette, again: true);
        Assert.Equal(2, merged.Count);
        Assert.NotSame(before, merged[1]);
        Assert.Equal(palette, merged[1].Source);
    });
}
