using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ClickTrail.Presentation.Controls;
using ClickTrail.Presentation.ViewModels;

namespace ClickTrail.Presentation.Views;

/// <summary>Ctrl+K: type part of a command's name, Up/Down to choose, Enter to run, Esc to close.</summary>
public sealed class CommandPaletteWindow : Window
{
    private readonly IReadOnlyList<PaletteEntry> _all;
    private readonly TextBox _query = new() { Margin = new Thickness(0, 0, 0, 8) };
    private readonly ListBox _list = new();
    private readonly TextBlock _none = new() { Text = T("No command has these letters."), Margin = new Thickness(12), IsHitTestVisible = false, Visibility = Visibility.Collapsed };

    public CommandPaletteWindow(IReadOnlyList<PaletteEntry> entries)
    {
        _all = entries;
        Title = T("Commands - ClickTrail");
        Width = 520;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        this.Dress();
        AutomationPropertiesName(_query, T("Type a command"));
        AutomationPropertiesName(_list, T("Commands"));

        var template = new DataTemplate(typeof(PaletteEntry));
        var row = new FrameworkElementFactory(typeof(DockPanel));
        row.SetValue(MinHeightProperty, 22.0);                                 // with the edges of a row, high enough to hit
        var keys = new FrameworkElementFactory(typeof(TextBlock));
        keys.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(PaletteEntry.Keys)));
        keys.SetValue(DockPanel.DockProperty, Dock.Right);
        keys.SetValue(TextBlock.MarginProperty, new Thickness(12, 0, 0, 0));
        keys.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        var title = new FrameworkElementFactory(typeof(TextBlock));
        title.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        title.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(PaletteEntry.Text)));
        row.AppendChild(keys);
        row.AppendChild(title);
        template.VisualTree = row;
        _list.ItemTemplate = template;

        _query.TextChanged += (_, _) => Refresh();
        _query.PreviewKeyDown += OnQueryKey;
        _list.MouseDoubleClick += (_, _) => Run();
        _list.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Run(); e.Handled = true; } };
        var hint = new TextBlock { Text = T("Type to filter · Up/Down · Enter runs · Esc closes"), Margin = new Thickness(0, 8, 0, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "ReviewMutedTextBrush");
        var panel = new StackPanel { Margin = new Thickness(14, 12, 14, 12) };
        _none.SetResourceReference(TextBlock.ForegroundProperty, "ReviewMutedTextBrush");
        panel.Children.Add(_query);
        panel.Children.Add(new Grid { Children = { _list, _none } });
        panel.Children.Add(hint);
        Content = panel;
        // The window keeps its height while one types, unless the screen is too low for it.
        double room = Math.Clamp(TextSize.Room.Height - 100, 60, 360);
        (_list.MinHeight, _list.MaxHeight) = (Math.Min(260, room), room);
        this.Grow();
        Loaded += (_, _) => { Refresh(); _query.Focus(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
    }

    private static void AutomationPropertiesName(DependencyObject d, string name) =>
        d.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, name);

    /// <summary>The commands shown for the current text: available ones only.</summary>
    internal IReadOnlyList<PaletteEntry> Visible => _all.Where(e => e.CanRun && e.Matches(_query.Text)).ToList();

    internal void Refresh()
    {
        _list.ItemsSource = Visible;
        _list.SelectedIndex = _list.Items.Count > 0 ? 0 : -1;
        _none.Visibility = _list.Items.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        Tell();
    }

    /// <summary>What is typed (tests).</summary>
    internal string Query { get => _query.Text; set => _query.Text = value; }

    internal void Choose(int row)
    {
        _list.SelectedIndex = Math.Clamp(row, 0, Math.Max(0, _list.Items.Count - 1));
        _list.ScrollIntoView(_list.SelectedItem);
        Tell();
    }

    /// <summary>The keyboard stays in the box, so a screen reader is told which command Enter runs.</summary>
    private void Tell() => ReadOut.Say(_query, _list.SelectedItem is PaletteEntry p ? T($"{p.Text}{(string.IsNullOrEmpty(p.Keys) ? "" : ", " + p.Keys)}, {_list.SelectedIndex + 1} of {_list.Items.Count}") : _none.Text);

    private void OnQueryKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down: Choose(_list.SelectedIndex + 1); e.Handled = true; break;
            case Key.Up: Choose(_list.SelectedIndex - 1); e.Handled = true; break;
            case Key.PageDown: Choose(_list.SelectedIndex + 10); e.Handled = true; break;
            case Key.PageUp: Choose(_list.SelectedIndex - 10); e.Handled = true; break;
            case Key.Enter: Run(); e.Handled = true; break;
        }
    }

    private void Run()
    {
        if (_list.SelectedItem is not PaletteEntry entry) return;
        Close();
        // After closing, so a command that opens a dialog gets the main window as its owner.
        Owner?.Dispatcher.BeginInvoke(() => { if (entry.Command.CanExecute(entry.Parameter)) entry.Command.Execute(entry.Parameter); });
    }
}

/// <summary>The first-run tour: a few short pages with Back, Next and Done.</summary>
public sealed class TourWindow : Window
{
    private int _page;
    private readonly IReadOnlyList<Tour.Page> _pages;
    private readonly TextBlock _title = new() { FontSize = 20, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private bool _told;
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), LineHeight = 20 };
    private readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _back = new() { Content = T("_Back"), MinWidth = 84, Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button _next = new() { Content = T("_Next"), MinWidth = 84, IsDefault = true };

    public TourWindow() : this(Tour.Pages.ToArray()) { }

    /// <summary>Any set of pages (the tour, or a single "What's new" page).</summary>
    public TourWindow(params Tour.Page[] pages)
    {
        _pages = pages;
        Title = T("Quick tour - ClickTrail");
        Width = 520;
        SizeToContent = SizeToContent.Height;
        MinHeight = 280;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        this.Dress();
        _count.SetResourceReference(TextBlock.ForegroundProperty, "ReviewMutedTextBrush");
        _back.ToolTip = T("Go back to the previous page.");
        _back.Click += (_, _) => Show(_page - 1);
        _next.Click += (_, _) => { if (_page == _pages.Count - 1) Close(); else Show(_page + 1); };
        var buttons = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(_count, Dock.Left);
        buttons.Children.Add(_count);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(right, Dock.Right);
        right.Children.Add(_back);
        right.Children.Add(_next);
        buttons.Children.Add(right);
        DockPanel.SetDock(buttons, Dock.Bottom);
        var root = new DockPanel { Margin = new Thickness(20, 16, 20, 16) };
        root.Children.Add(buttons);
        var body = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        body.Children.Add(_title);
        body.Children.Add(_text);
        // Long news on a low screen: the page scrolls, also with the keyboard.
        var scroller = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        LongPage.SetName(scroller, T("Page"));
        LongPage.SetKeepsClear(scroller, true);
        root.Children.Add(scroller);
        Content = root;
        this.Grow();
        System.Windows.Automation.AutomationProperties.SetHeadingLevel(_title, System.Windows.Automation.AutomationHeadingLevel.Level1);
        Show(0);
        // The keyboard is on the button, so a screen reader is told what the page says.
        Loaded += (_, _) => { _told = true; _next.Focus(); Tell(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
    }

    internal int Page => _page;

    internal void Show(int page)
    {
        _page = Math.Clamp(page, 0, _pages.Count - 1);
        _title.Text = _pages[_page].Title;
        _text.Text = _pages[_page].Text;
        _count.Text = Progress(_page, _pages.Count);
        _back.Visibility = _pages.Count == 1 ? Visibility.Collapsed : Visibility.Visible;
        _back.IsEnabled = _page > 0;
        _next.Content = _page == _pages.Count - 1 ? T("_Done") : T("_Next");
        _next.ToolTip = _page == _pages.Count - 1
            ? T("Close the tour and start using ClickTrail. Open it again any time from Help.")
            : T("Go to the next page. Press Esc to close the tour at any time; open it again from Help.");
        if (_told) Tell();
    }

    private void Tell() => ReadOut.Say(_next, $"{_title.Text}. {_text.Text}" + (_pages.Count > 1 ? T($" Page {_page + 1} of {_pages.Count}.") : ""));

    /// <summary>"●●○○○   Page 2 of 5": where you are, as dots and in words. Nothing for a single page.</summary>
    internal static string Progress(int page, int count) =>
        count <= 1 ? "" : new string('\u25CF', page + 1) + new string('\u25CB', count - page - 1) + "   " + T($"Page {page + 1} of {count}");
}
