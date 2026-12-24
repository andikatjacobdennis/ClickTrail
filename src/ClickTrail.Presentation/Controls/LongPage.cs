using System.Windows;
using System.Windows.Controls;

namespace ClickTrail.Presentation.Controls;

/// <summary>
/// A page that is longer than its place can be moved with the keyboard: while there is something to move, the page is a stop of the Tab key, and
/// the arrows, Page Up and Page Down move it. Without this, words below the last button could only be reached with a mouse.
/// </summary>
public static class LongPage
{
    public static readonly DependencyProperty NameProperty = DependencyProperty.RegisterAttached("Name", typeof(string), typeof(LongPage), new PropertyMetadata(null, (o, e) =>
    {
        if (o is not ScrollViewer page || e.NewValue is not string name) return;
        System.Windows.Automation.AutomationProperties.SetName(page, name);
        if (e.OldValue is null) Follow(page);
    }));

    /// <summary>What a screen reader calls the page.</summary>
    public static string? GetName(DependencyObject o) => (string?)o.GetValue(NameProperty);
    public static void SetName(DependencyObject o, string? value) => o.SetValue(NameProperty, value);

    /// <summary>
    /// True for a page whose words and fields end before its scroll bar. The new look draws the bar over the page; the old one gives it a place of
    /// its own. A page that needs no bar keeps its whole width.
    /// </summary>
    public static readonly DependencyProperty KeepsClearProperty = DependencyProperty.RegisterAttached("KeepsClear", typeof(bool), typeof(LongPage), new PropertyMetadata(false, (o, e) =>
    {
        if (o is not ScrollViewer page) return;
        page.ScrollChanged -= MakeRoom;
        if (e.NewValue is true) page.ScrollChanged += MakeRoom;
    }));

    public static bool GetKeepsClear(DependencyObject o) => (bool)o.GetValue(KeepsClearProperty);
    public static void SetKeepsClear(DependencyObject o, bool value) => o.SetValue(KeepsClearProperty, value);

    /// <summary>The margin that the content of the page has by itself.</summary>
    private static readonly DependencyProperty OwnMarginProperty = DependencyProperty.RegisterAttached("OwnMargin", typeof(Thickness?), typeof(LongPage));

    /// <summary>The room that the bar takes at the edge of the page.</summary>
    private const double Bar = 14;

    private static void MakeRoom(object sender, ScrollChangedEventArgs e)
    {
        if (sender is not ScrollViewer { Content: FrameworkElement content } page || !ReferenceEquals(e.OriginalSource, page)) return;
        if (content.GetValue(OwnMarginProperty) is not Thickness own) content.SetValue(OwnMarginProperty, own = content.Margin);
        bool over = page.ScrollableHeight > 0 && page.ViewportWidth > page.ActualWidth - 4;
        var margin = over ? own with { Right = Math.Max(own.Right, Bar) } : own;
        if (content.Margin != margin) content.SetCurrentValue(FrameworkElement.MarginProperty, margin);
    }

    private static void Follow(ScrollViewer page)
    {
        page.Focusable = page.ScrollableHeight > 0;
        page.ScrollChanged += (_, e) => { if (ReferenceEquals(e.OriginalSource, page)) page.Focusable = page.ScrollableHeight > 0; };
    }
}
