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

    private static void Follow(ScrollViewer page)
    {
        page.Focusable = page.ScrollableHeight > 0;
        page.ScrollChanged += (_, e) => { if (ReferenceEquals(e.OriginalSource, page)) page.Focusable = page.ScrollableHeight > 0; };
    }
}
